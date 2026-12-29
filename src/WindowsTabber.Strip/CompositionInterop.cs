using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Graphics.DirectX;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using Windows.Win32.Foundation;
using WinRT;

namespace WindowsTabber.Strip;

/// <summary>
/// Minimal AOT-safe COM vtable wrappers for Windows.UI.Composition desktop interop.
/// Avoids runtime [ComImport] marshaling so Native AOT can compile this layer cleanly.
/// </summary>
internal static unsafe class CompositionInterop
{
    private static readonly Guid IidCompositorDesktopInterop = new("29E691FA-4567-4DCA-B319-D0F207EB6807");
    private static readonly Guid IidCompositorInterop = new("25297D5C-3AD4-4C9C-B5CF-E36A38512330");
    private static readonly Guid IidDrawingSurfaceInterop = new("FD04E6E3-FE0C-4C3C-AB19-A07601A576EE");

    public static DesktopWindowTarget CreateDesktopWindowTarget(Compositor compositor, nint hwnd, bool isTopmost)
    {
        nint compositorPtr = ((IWinRTObject)compositor).NativeObject.ThisPtr;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(compositorPtr, IidCompositorDesktopInterop, out nint interopPtr));

        try
        {
            // ICompositorDesktopInterop vtable: 0=QI, 1=AddRef, 2=Release, 3=CreateDesktopWindowTarget.
            void** vtable = *(void***)interopPtr;
            var createTarget = (delegate* unmanaged[Stdcall]<nint, nint, int, nint*, int>)vtable[3];
            nint rawTarget = 0;
            int hr = createTarget(interopPtr, hwnd, isTopmost ? 1 : 0, &rawTarget);
            Marshal.ThrowExceptionForHR(hr);

            try
            {
                return MarshalInspectable<DesktopWindowTarget>.FromAbi(rawTarget);
            }
            finally
            {
                Marshal.Release(rawTarget);
            }
        }
        finally
        {
            Marshal.Release(interopPtr);
        }
    }

    public static CompositionGraphicsDevice CreateGraphicsDevice(Compositor compositor, nint d2dDevicePtr)
    {
        nint compositorPtr = ((IWinRTObject)compositor).NativeObject.ThisPtr;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(compositorPtr, IidCompositorInterop, out nint interopPtr));

        try
        {
            // ICompositorInterop vtable: 3=SurfaceForHandle, 4=SurfaceForSwapChain, 5=CreateGraphicsDevice.
            void** vtable = *(void***)interopPtr;
            var createDevice = (delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)vtable[5];
            nint rawDevice = 0;
            int hr = createDevice(interopPtr, d2dDevicePtr, &rawDevice);
            Marshal.ThrowExceptionForHR(hr);

            try
            {
                return MarshalInspectable<CompositionGraphicsDevice>.FromAbi(rawDevice);
            }
            finally
            {
                Marshal.Release(rawDevice);
            }
        }
        finally
        {
            Marshal.Release(interopPtr);
        }
    }

    public static CompositionDrawingSurface CreateDrawingSurface(CompositionGraphicsDevice device, int width, int height) =>
        device.CreateDrawingSurface(
            new Size(Math.Max(1, width), Math.Max(1, height)),
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            DirectXAlphaMode.Premultiplied);

    public static nint BeginSurfaceDraw(CompositionDrawingSurface surface, Guid iid, out System.Drawing.Point offset)
    {
        nint surfacePtr = ((IWinRTObject)surface).NativeObject.ThisPtr;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(surfacePtr, IidDrawingSurfaceInterop, out nint interopPtr));

        try
        {
            // ICompositionDrawingSurfaceInterop vtable: 3=BeginDraw, 4=EndDraw, 5=Resize.
            void** vtable = *(void***)interopPtr;
            var beginDraw = (delegate* unmanaged[Stdcall]<nint, RECT*, Guid*, void**, System.Drawing.Point*, int>)vtable[3];
            void* updateObj = null;
            System.Drawing.Point localOffset = default;
            int hr = beginDraw(interopPtr, null, &iid, &updateObj, &localOffset);
            Marshal.ThrowExceptionForHR(hr);
            offset = localOffset;
            return (nint)updateObj;
        }
        finally
        {
            Marshal.Release(interopPtr);
        }
    }

    public static void EndSurfaceDraw(CompositionDrawingSurface surface)
    {
        nint surfacePtr = ((IWinRTObject)surface).NativeObject.ThisPtr;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(surfacePtr, IidDrawingSurfaceInterop, out nint interopPtr));

        try
        {
            void** vtable = *(void***)interopPtr;
            var endDraw = (delegate* unmanaged[Stdcall]<nint, int>)vtable[4];
            Marshal.ThrowExceptionForHR(endDraw(interopPtr));
        }
        finally
        {
            Marshal.Release(interopPtr);
        }
    }

    public static void ResizeSurface(CompositionDrawingSurface surface, int width, int height)
    {
        nint surfacePtr = ((IWinRTObject)surface).NativeObject.ThisPtr;
        Marshal.ThrowExceptionForHR(Marshal.QueryInterface(surfacePtr, IidDrawingSurfaceInterop, out nint interopPtr));

        try
        {
            void** vtable = *(void***)interopPtr;
            var resize = (delegate* unmanaged[Stdcall]<nint, SIZE, int>)vtable[5];
            SIZE size = new() { cx = Math.Max(1, width), cy = Math.Max(1, height) };
            Marshal.ThrowExceptionForHR(resize(interopPtr, size));
        }
        finally
        {
            Marshal.Release(interopPtr);
        }
    }
}
