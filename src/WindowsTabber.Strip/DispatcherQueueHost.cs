using System.Runtime.InteropServices;
using Windows.UI.Composition;
using Windows.Win32;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct3D;
using Windows.Win32.Graphics.Direct3D11;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.Graphics.Dxgi;

namespace WindowsTabber.Strip;

/// <summary>
/// Owns the thread's WinRT DispatcherQueue, shared Composition Compositor,
/// and Direct3D/Direct2D/DirectWrite factories for all tab strips.
/// Must be created on the single UI thread before instantiating Compositor.
/// </summary>
public sealed unsafe class DispatcherQueueHost : IDisposable
{
    private const int DqTypeThreadCurrent = 2;
    private const int DqtatComNone = 0;

    private nint _queueController;
    private ID3D11Device* _d3dDevice;
    private ID2D1Device* _d2dDevice;
    private IDWriteFactory* _dwriteFactory;
    private bool _disposed;

    public Compositor Compositor { get; } = null!;
    public CompositionGraphicsDevice GraphicsDevice { get; } = null!;
    public bool IsSoftwareRenderer { get; private set; }
    internal IDWriteFactory* DWriteFactory => _dwriteFactory;

    [StructLayout(LayoutKind.Sequential)]
    private struct DispatcherQueueOptions { public int Size; public int ThreadType; public int ApartmentType; }

    [DllImport("CoreMessaging.dll", ExactSpelling = true)]
    private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint dispatcherQueueController);

    public DispatcherQueueHost() : this(forceWarp: false) { }

    public DispatcherQueueHost(bool forceWarp)
    {
        try
        {
            DispatcherQueueOptions options = new() { Size = sizeof(DispatcherQueueOptions), ThreadType = DqTypeThreadCurrent, ApartmentType = DqtatComNone };
            Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(options, out _queueController));
            Compositor = new Compositor();
            _d3dDevice = CreateD3DDevice(forceWarp, out bool isWarp);
            IsSoftwareRenderer = isWarp;
            _d2dDevice = CreateD2DDevice(_d3dDevice);
            _dwriteFactory = CreateDWriteFactory();
            GraphicsDevice = CompositionInterop.CreateGraphicsDevice(Compositor, (nint)_d2dDevice);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void TrimGraphicsMemory()
    {
        if (_disposed || _d3dDevice is null) { return; }
        Guid dxgi3Iid = typeof(IDXGIDevice3).GUID;
        if (Marshal.QueryInterface((nint)_d3dDevice, dxgi3Iid, out nint ptr) >= 0 && ptr != 0)
        {
            IDXGIDevice3* dxgi3 = (IDXGIDevice3*)ptr;
            try { dxgi3->Trim(); }
            finally { dxgi3->Release(); }
        }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        GraphicsDevice?.Dispose();
        Compositor?.Dispose();
        if (_dwriteFactory is not null) { _dwriteFactory->Release(); _dwriteFactory = null; }
        if (_d2dDevice is not null) { _d2dDevice->Release(); _d2dDevice = null; }
        if (_d3dDevice is not null) { _d3dDevice->Release(); _d3dDevice = null; }
        if (_queueController != 0) { Marshal.Release(_queueController); _queueController = 0; }
    }

    private static ID3D11Device* CreateD3DDevice(bool forceWarp, out bool isWarp)
    {
        D3D_FEATURE_LEVEL[] levels =
        [
            D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_11_1,
            D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_11_0,
            D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_10_1,
            D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_10_0
        ];
        if (!forceWarp)
        {
            ID3D11Device* hw = TryCreateDevice(D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_HARDWARE, levels, out _);
            if (hw is not null) { isWarp = false; return hw; }
        }

        // Fall back to the software WARP rasterizer when hardware Direct3D 11 creation fails.
        ID3D11Device* warp = TryCreateDevice(D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_WARP, levels, out Windows.Win32.Foundation.HRESULT hr);
        if (warp is null) { hr.ThrowOnFailure(); }
        isWarp = true;
        return warp;
    }

    private static ID3D11Device* TryCreateDevice(D3D_DRIVER_TYPE driver, D3D_FEATURE_LEVEL[] levels, out Windows.Win32.Foundation.HRESULT hr)
    {
        D3D_FEATURE_LEVEL achieved = default;
        ID3D11Device* d3d = null;
        fixed (D3D_FEATURE_LEVEL* pLevels = levels)
        {
            hr = PInvoke.D3D11CreateDevice(
                null, driver, Windows.Win32.Foundation.HMODULE.Null,
                D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_BGRA_SUPPORT, pLevels, (uint)levels.Length, 7, &d3d, &achieved, null);
        }
        return hr.Succeeded ? d3d : null;
    }

    private static ID2D1Device* CreateD2DDevice(ID3D11Device* d3dDevice)
    {
        Guid dxgiIid = typeof(IDXGIDevice).GUID;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface((nint)d3dDevice, dxgiIid, out nint dxgiPtr));
        IDXGIDevice* dxgiDevice = (IDXGIDevice*)dxgiPtr;
        try
        {
            ID2D1Device* d2dDevice = null;
            PInvoke.D2D1CreateDevice(dxgiDevice, null, &d2dDevice).ThrowOnFailure();
            return d2dDevice;
        }
        finally
        {
            dxgiDevice->Release();
        }
    }

    private static IDWriteFactory* CreateDWriteFactory()
    {
        Guid dwriteIid = typeof(IDWriteFactory).GUID;
        Windows.Win32.System.Com.IUnknown* dwriteUnknown = null;
        PInvoke.DWriteCreateFactory(DWRITE_FACTORY_TYPE.DWRITE_FACTORY_TYPE_SHARED, &dwriteIid, (void**)&dwriteUnknown).ThrowOnFailure();
        return (IDWriteFactory*)dwriteUnknown;
    }
}
