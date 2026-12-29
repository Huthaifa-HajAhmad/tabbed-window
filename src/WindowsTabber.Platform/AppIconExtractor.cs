using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using WindowsTabber.Core;

namespace WindowsTabber.Platform;

/// <summary>
/// Non-blocking background app-icon extractor using WIC (Windows Imaging Component, Windows'
/// built-in image decoder) to turn an icon handle into 32-bit PBGRA (premultiplied Blue-Green-Red-Alpha)
/// pixels. Runs on a dedicated STA (single-threaded COM apartment) worker because SHGetFileInfoW
/// recommends off-UI-thread calls, and never sends blocking WM_GETICON messages to foreign windows.
/// </summary>
public sealed unsafe class AppIconExtractor : IDisposable
{
    private const int MaxCacheEntries = 128;
    private const int GclpHicon = -14;
    private const int GclpHiconSm = -34;
    private const uint ShgfiIcon = 0x100;
    private const uint ShgfiSmallIcon = 0x1;
    private const uint ClsCtxInprocServer = 0x1;

    private static readonly Guid ClsidWicFactory = new("CACAF262-9370-4615-A13B-9F5539DA4C0A");
    private static readonly Guid IidWicFactory = new("EC5EC8A9-C395-4314-9C77-54D7A935FF70");
    private static readonly Guid Format32bppPbgra = new("6FDDC324-4E03-4BFE-B185-3D77768DC910");

    private readonly record struct IconRequest(string CacheKey, nint CopiedIcon, string? ExePath);
    private readonly record struct IconCompleted(string CacheKey, IconBitmapData? Bitmap);

    private readonly Dictionary<string, IconBitmapData?> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<string> _lruOrder = [];
    private readonly HashSet<string> _inFlight = new(StringComparer.OrdinalIgnoreCase);
    private readonly BlockingCollection<IconRequest> _requests = new();
    private readonly ConcurrentQueue<IconCompleted> _completed = new();
    private readonly Thread _worker;
    private volatile bool _disposed;

    public AppIconExtractor()
    {
        _worker = new Thread(WorkerLoop) { IsBackground = true, Name = "WindowsTabber.IconWorker" };
        _worker.SetApartmentState(ApartmentState.STA);
        _worker.Start();
    }

    public bool TryGetCached(string cacheKey, out IconBitmapData? bitmap) =>
        _cache.TryGetValue(cacheKey, out bitmap);

    public static string BuildCacheKey(nint hwnd, string? exePath)
    {
        string? name = string.IsNullOrEmpty(exePath) ? null : Path.GetFileName(exePath);
        if (string.IsNullOrEmpty(exePath) || string.Equals(name, "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            return $"hwnd:{hwnd}";
        }

        return exePath.ToLowerInvariant();
    }

    public IconBitmapData? GetOrRequest(nint hwnd, out string cacheKey)
    {
        string? exePath = WindowEligibilityInspector.TryGetProcessPath(hwnd);
        cacheKey = BuildCacheKey(hwnd, exePath);
        if (_cache.TryGetValue(cacheKey, out IconBitmapData? existing))
        {
            TouchLru(cacheKey);
            return existing;
        }

        if (_disposed || !_inFlight.Add(cacheKey)) { return null; }

        // CopyIcon immediately so any borrowed class icon is safely owned by the worker thread.
        nint borrowed = GetClassLongPtrW(hwnd, GclpHiconSm);
        if (borrowed == 0) { borrowed = GetClassLongPtrW(hwnd, GclpHicon); }
        nint copied = borrowed != 0 ? CopyIcon(borrowed) : 0;

        try
        {
            _requests.Add(new IconRequest(cacheKey, copied, exePath));
        }
        catch (InvalidOperationException)
        {
            if (copied != 0) { _ = DestroyIcon(copied); }
            _inFlight.Remove(cacheKey);
        }

        return null;
    }

    public bool DrainCompleted(Action<string, IconBitmapData?>? onIconReady = null)
    {
        bool any = false;
        while (_completed.TryDequeue(out IconCompleted item))
        {
            _inFlight.Remove(item.CacheKey);
            PutCache(item.CacheKey, item.Bitmap);
            onIconReady?.Invoke(item.CacheKey, item.Bitmap);
            any = true;
        }

        return any;
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _requests.CompleteAdding();
        bool exited = _worker.Join(1500);
        if (!exited)
        {
            // Keep the queue alive if a Shell/AV call is still inside the worker so it never hits ObjectDisposedException.
            return;
        }

        while (_requests.TryTake(out IconRequest leftover))
        {
            if (leftover.CopiedIcon != 0) { _ = DestroyIcon(leftover.CopiedIcon); }
        }
        _requests.Dispose();
    }

    private void PutCache(string key, IconBitmapData? value)
    {
        if (_cache.ContainsKey(key))
        {
            _cache[key] = value;
            TouchLru(key);
            return;
        }

        if (_cache.Count >= MaxCacheEntries && _lruOrder.First is { } oldest)
        {
            _cache.Remove(oldest.Value);
            _lruOrder.RemoveFirst();
        }

        _cache[key] = value;
        _lruOrder.AddLast(key);
    }

    private void TouchLru(string key)
    {
        LinkedListNode<string>? node = _lruOrder.Find(key);
        if (node is not null && node != _lruOrder.Last)
        {
            _lruOrder.Remove(node);
            _lruOrder.AddLast(node);
        }
    }

    private void WorkerLoop()
    {
        using ComApartmentScope com = new();
        Guid clsid = ClsidWicFactory;
        Guid iid = IidWicFactory;
        int hr = CoCreateInstance(&clsid, 0, ClsCtxInprocServer, &iid, out nint wicFactory);
        if (hr < 0) { wicFactory = 0; }

        try
        {
            foreach (IconRequest req in _requests.GetConsumingEnumerable())
            {
                IconBitmapData? bitmap = ProcessRequest(wicFactory, req);
                _completed.Enqueue(new IconCompleted(req.CacheKey, bitmap));
            }
        }
        catch (ObjectDisposedException) { }
        finally
        {
            if (wicFactory != 0) { Marshal.Release(wicFactory); }
        }
    }

    private static IconBitmapData? ProcessRequest(nint wicFactory, IconRequest req)
    {
        nint icon = req.CopiedIcon;
        bool ownIcon = icon != 0;
        try
        {
            if (icon == 0 && !string.IsNullOrEmpty(req.ExePath))
            {
                icon = ExtractFromExecutable(req.ExePath);
                ownIcon = icon != 0;
            }

            if (icon == 0 || wicFactory == 0) { return null; }
            return DecodeIconWithWic(wicFactory, icon);
        }
        finally
        {
            if (ownIcon && icon != 0) { _ = DestroyIcon(icon); }
        }
    }

    private static nint ExtractFromExecutable(string exePath)
    {
        ShFileInfoW info = default;
        nint result = SHGetFileInfoW(exePath, 0, &info, (uint)sizeof(ShFileInfoW), ShgfiIcon | ShgfiSmallIcon);
        if (result != 0 && info.Icon != 0) { return info.Icon; }

        nint small = 0;
        uint count = ExtractIconExW(exePath, 0, null, &small, 1);
        return count > 0 ? small : 0;
    }

    private static IconBitmapData? DecodeIconWithWic(nint factory, nint hIcon)
    {
        nint bitmap = 0;
        nint converter = 0;
        try
        {
            if (!TryCreateConverterFromIcon(factory, hIcon, out bitmap, out converter)) { return null; }
            return ReadConvertedPixels(converter);
        }
        finally
        {
            if (converter != 0) { Marshal.Release(converter); }
            if (bitmap != 0) { Marshal.Release(bitmap); }
        }
    }

    private static bool TryCreateConverterFromIcon(nint factory, nint hIcon, out nint bitmap, out nint converter)
    {
        bitmap = 0;
        converter = 0;
        nint localBmp = 0, localConv = 0;
        void** fvt = *(void***)factory;
        var createFromIcon = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)fvt[22];
        if (createFromIcon(factory, hIcon, &localBmp) < 0 || localBmp == 0) { return false; }
        bitmap = localBmp;

        var createConverter = (delegate* unmanaged[Stdcall]<nint, nint*, int>)fvt[10];
        if (createConverter(factory, &localConv) < 0 || localConv == 0) { return false; }
        converter = localConv;

        void** cvt = *(void***)converter;
        var init = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, int, nint, double, int, int>)cvt[8];
        Guid dstFmt = Format32bppPbgra;
        return init(converter, bitmap, &dstFmt, 0, 0, 0.0, 0) >= 0;
    }

    private static IconBitmapData? ReadConvertedPixels(nint converter)
    {
        void** cvt = *(void***)converter;
        var getSize = (delegate* unmanaged[Stdcall]<nint, uint*, uint*, int>)cvt[3];
        uint width = 0, height = 0;
        if (getSize(converter, &width, &height) < 0 || width == 0 || height == 0 || width > 256 || height > 256) { return null; }

        uint stride = width * 4;
        byte[] pixels = new byte[stride * height];
        var copyPixels = (delegate* unmanaged[Stdcall]<nint, nint, uint, uint, byte*, int>)cvt[7];
        fixed (byte* pPixels = pixels)
        {
            if (copyPixels(converter, 0, stride, (uint)pixels.Length, pPixels) < 0) { return null; }
        }

        return new IconBitmapData((int)width, (int)height, pixels);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfoW { public nint Icon; public int Index; public uint Attributes; public fixed char DisplayName[260]; public fixed char TypeName[80]; }

    [DllImport("ole32.dll", ExactSpelling = true)] private static extern int CoCreateInstance(Guid* rclsid, nint pUnkOuter, uint clsContext, Guid* riid, out nint ppv);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetClassLongPtrW(nint hwnd, int index);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint CopyIcon(nint hIcon);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyIcon(nint hIcon);
    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern nint SHGetFileInfoW(string path, uint attrs, ShFileInfoW* info, uint size, uint flags);
    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern uint ExtractIconExW(string path, int index, nint* large, nint* small, uint count);
}
