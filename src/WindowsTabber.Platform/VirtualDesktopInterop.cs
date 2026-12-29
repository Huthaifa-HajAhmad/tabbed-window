using System.Runtime.InteropServices;

namespace WindowsTabber.Platform;

/// <summary>
/// Explicitly initializes a single-threaded COM apartment (STA) on the UI thread
/// and balances CoUninitialize only when CoInitializeEx succeeded.
/// Required for reliable Native AOT COM/Shell/WinRT behavior.
/// </summary>
public sealed class ComApartmentScope : IDisposable
{
    private const uint CoInitApartmentThreaded = 0x2;
    private const int RpcEChangedMode = unchecked((int)0x80010106);

    private bool _shouldUninitialize;
    private bool _disposed;

    public ComApartmentScope()
    {
        int hr = CoInitializeEx(0, CoInitApartmentThreaded);
        if (hr >= 0)
        {
            _shouldUninitialize = true;
        }
        else if (hr != RpcEChangedMode)
        {
            Marshal.ThrowExceptionForHR(hr);
        }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        if (_shouldUninitialize)
        {
            _shouldUninitialize = false;
            CoUninitialize();
        }
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(nint reserved, uint coInit);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();
}

/// <summary>
/// Native AOT-safe raw COM (Component Object Model) vtable (virtual method table) wrapper for
/// IVirtualDesktopManager. Never fails hard if Windows disables virtual desktop queries; degrades cleanly.
/// </summary>
public sealed unsafe class VirtualDesktopManager : IDisposable
{
    private static readonly Guid ClsidVirtualDesktopManager = new("AA509086-5CA9-4C25-8F95-589D3C07B48A");
    private static readonly Guid IidVirtualDesktopManager = new("A5CD92FF-29BE-454C-8D04-D82879FB3F1B");
    private const uint ClsCtxInprocServer = 0x1;

    private nint _managerPtr;
    private bool _disposed;

    public bool IsAvailable => _managerPtr != 0;

    public VirtualDesktopManager()
    {
        Guid clsid = ClsidVirtualDesktopManager;
        Guid iid = IidVirtualDesktopManager;
        int hr = CoCreateInstance(&clsid, 0, ClsCtxInprocServer, &iid, out nint ptr);
        if (hr >= 0 && ptr != 0)
        {
            _managerPtr = ptr;
        }
    }

    public bool? IsWindowOnCurrentDesktop(nint hwnd)
    {
        if (_managerPtr == 0 || hwnd == 0) { return null; }
        void** vtable = *(void***)_managerPtr;
        var isCurrent = (delegate* unmanaged[Stdcall]<nint, nint, int*, int>)vtable[3];
        int result = 0;
        int hr = isCurrent(_managerPtr, hwnd, &result);
        return hr >= 0 ? result != 0 : null;
    }

    public Guid? TryGetWindowDesktopId(nint hwnd)
    {
        if (_managerPtr == 0 || hwnd == 0) { return null; }
        void** vtable = *(void***)_managerPtr;
        var getId = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, int>)vtable[4];
        Guid desktopId = Guid.Empty;
        int hr = getId(_managerPtr, hwnd, &desktopId);
        return hr >= 0 && desktopId != Guid.Empty ? desktopId : null;
    }

    public bool TryMoveWindowToDesktop(nint hwnd, Guid desktopId)
    {
        if (_managerPtr == 0 || hwnd == 0 || desktopId == Guid.Empty) { return false; }
        void** vtable = *(void***)_managerPtr;
        var move = (delegate* unmanaged[Stdcall]<nint, nint, Guid*, int>)vtable[5];
        Guid idCopy = desktopId;
        return move(_managerPtr, hwnd, &idCopy) >= 0;
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        if (_managerPtr != 0)
        {
            Marshal.Release(_managerPtr);
            _managerPtr = 0;
        }
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoCreateInstance(Guid* rclsid, nint pUnkOuter, uint clsContext, Guid* riid, out nint ppv);
}
