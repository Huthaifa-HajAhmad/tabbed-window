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
    internal IDWriteFactory* DWriteFactory => _dwriteFactory;

    [StructLayout(LayoutKind.Sequential)]
    private struct DispatcherQueueOptions { public int Size; public int ThreadType; public int ApartmentType; }

    [DllImport("CoreMessaging.dll", ExactSpelling = true)]
    private static extern int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint dispatcherQueueController);

    public DispatcherQueueHost()
    {
        try
        {
            DispatcherQueueOptions options = new() { Size = sizeof(DispatcherQueueOptions), ThreadType = DqTypeThreadCurrent, ApartmentType = DqtatComNone };
            Marshal.ThrowExceptionForHR(CreateDispatcherQueueController(options, out _queueController));
            Compositor = new Compositor();
            _d3dDevice = CreateD3DDevice();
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

    private static ID3D11Device* CreateD3DDevice()
    {
        D3D_FEATURE_LEVEL[] levels = [D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_11_1, D3D_FEATURE_LEVEL.D3D_FEATURE_LEVEL_11_0];
        D3D_FEATURE_LEVEL achieved = default;
        ID3D11Device* d3d = null;
        fixed (D3D_FEATURE_LEVEL* pLevels = levels)
        {
            PInvoke.D3D11CreateDevice(
                null, D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_HARDWARE, Windows.Win32.Foundation.HMODULE.Null,
                D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_BGRA_SUPPORT, pLevels, (uint)levels.Length, 7, &d3d, &achieved, null).ThrowOnFailure();
        }
        return d3d;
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
