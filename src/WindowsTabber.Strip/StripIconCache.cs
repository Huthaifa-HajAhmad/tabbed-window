using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.Dxgi.Common;
using WindowsTabber.Core;

namespace WindowsTabber.Strip;

/// <summary>
/// Bounded per-strip cache converting premultiplied BGRA (Blue-Green-Red-Alpha) icon buffers
/// into Direct2D bitmaps lazily during Redraw and releasing every ID2D1Bitmap cleanly on eviction or Dispose.
/// </summary>
internal sealed unsafe class StripIconCache : IDisposable
{
    private const int MaxEntries = 128;

    private readonly Dictionary<string, IconBitmapData?> _raw = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, nint> _bitmaps = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<string> _lruOrder = [];
    private bool _disposed;

    public bool SetIcon(string key, IconBitmapData? bitmap)
    {
        if (_disposed || string.IsNullOrEmpty(key)) { return false; }
        if (_raw.TryGetValue(key, out IconBitmapData? existing) && ReferenceEquals(existing, bitmap))
        {
            TouchLru(key);
            return false;
        }

        ReleaseBitmap(key);
        if (!_raw.ContainsKey(key) && _raw.Count >= MaxEntries && _lruOrder.First is { } oldest)
        {
            string victim = oldest.Value;
            _lruOrder.RemoveFirst();
            _raw.Remove(victim);
            ReleaseBitmap(victim);
        }

        _raw[key] = bitmap;
        TouchLru(key);
        return true;
    }

    public ID2D1Bitmap* GetBitmap(ID2D1DeviceContext* ctx, string? key)
    {
        if (_disposed || string.IsNullOrEmpty(key)) { return null; }
        if (_bitmaps.TryGetValue(key, out nint existing)) { return (ID2D1Bitmap*)existing; }
        if (!_raw.TryGetValue(key, out IconBitmapData? data) || data is null || data.Width <= 0 || data.Height <= 0) { return null; }

        uint stride = (uint)(data.Width * 4);
        D2D_SIZE_U size = new() { width = (uint)data.Width, height = (uint)data.Height };
        D2D1_BITMAP_PROPERTIES props = new()
        {
            pixelFormat = new D2D1_PIXEL_FORMAT { format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM, alphaMode = D2D1_ALPHA_MODE.D2D1_ALPHA_MODE_PREMULTIPLIED },
            dpiX = DpiScale.BaselineDpi,
            dpiY = DpiScale.BaselineDpi
        };

        ID2D1Bitmap* created = null;
        fixed (byte* pData = data.PremultipliedBgra) { ctx->CreateBitmap(size, pData, stride, &props, &created); }
        if (created is not null) { _bitmaps[key] = (nint)created; }
        return created;
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        foreach (nint ptr in _bitmaps.Values)
        {
            if (ptr != 0) { ((ID2D1Bitmap*)ptr)->Release(); }
        }
        _bitmaps.Clear();
        _raw.Clear();
        _lruOrder.Clear();
    }

    private void TouchLru(string key)
    {
        LinkedListNode<string>? node = _lruOrder.Find(key);
        if (node is null) { _lruOrder.AddLast(key); }
        else if (node != _lruOrder.Last) { _lruOrder.Remove(node); _lruOrder.AddLast(node); }
    }

    private void ReleaseBitmap(string key)
    {
        if (_bitmaps.Remove(key, out nint ptr) && ptr != 0) { ((ID2D1Bitmap*)ptr)->Release(); }
    }
}
