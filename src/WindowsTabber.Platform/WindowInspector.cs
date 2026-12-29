using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.Security;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.WindowsAndMessaging;
using WindowsTabber.Core;

namespace WindowsTabber.Platform;

/// <summary>
/// Read-only Win32 window queries. Never sends blocking messages to other processes.
/// </summary>
public static unsafe class WindowInspector
{
    private const int VirtualKeyControl = 0x11;

    public static bool IsWindowAlive(nint hwnd) =>
        hwnd != 0 && PInvoke.IsWindow((HWND)hwnd);

    public static bool IsWindowVisible(nint hwnd) =>
        hwnd != 0 && PInvoke.IsWindowVisible((HWND)hwnd);

    public static bool IsWindowMinimized(nint hwnd) =>
        hwnd != 0 && PInvoke.IsIconic((HWND)hwnd);

    public static nint GetForegroundHwnd() =>
        (nint)PInvoke.GetForegroundWindow().Value;

    public static bool IsControlKeyDown() =>
        (PInvoke.GetAsyncKeyState(VirtualKeyControl) & 0x8000) != 0;

    public static (int X, int Y) GetCursorPosition()
    {
        System.Drawing.Point point;
        return PInvoke.GetCursorPos(&point) ? (point.X, point.Y) : (0, 0);
    }

    public static WindowIdentity? TryGetIdentity(nint hwnd)
    {
        if (!IsWindowAlive(hwnd))
        {
            return null;
        }

        uint pid = 0;
        uint threadId = PInvoke.GetWindowThreadProcessId((HWND)hwnd, &pid);
        if (threadId == 0 || pid == 0)
        {
            return null;
        }

        HANDLE process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process.IsNull)
        {
            return null;
        }

        try
        {
            System.Runtime.InteropServices.ComTypes.FILETIME creation;
            System.Runtime.InteropServices.ComTypes.FILETIME exit;
            System.Runtime.InteropServices.ComTypes.FILETIME kernel;
            System.Runtime.InteropServices.ComTypes.FILETIME user;

            if (!PInvoke.GetProcessTimes(process, &creation, &exit, &kernel, &user))
            {
                return null;
            }

            long fileTime = ((long)creation.dwHighDateTime << 32) | (uint)creation.dwLowDateTime;
            long startTicksUtc = DateTime.FromFileTimeUtc(fileTime).Ticks;
            return new WindowIdentity(hwnd, pid, startTicksUtc);
        }
        finally
        {
            PInvoke.CloseHandle(process);
        }
    }

    public static bool IsWindowElevated(nint hwnd)
    {
        uint pid = 0;
        if (PInvoke.GetWindowThreadProcessId((HWND)hwnd, &pid) == 0 || pid == 0)
        {
            return true;
        }

        HANDLE process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process.IsNull)
        {
            // Fail closed: if we cannot inspect a process, treat it as elevated and skip grouping it.
            return true;
        }

        try
        {
            HANDLE token;
            if (!PInvoke.OpenProcessToken(process, TOKEN_ACCESS_MASK.TOKEN_QUERY, &token))
            {
                return true;
            }

            try
            {
                TOKEN_ELEVATION elevation;
                uint returned = 0;
                bool ok = PInvoke.GetTokenInformation(
                    token,
                    TOKEN_INFORMATION_CLASS.TokenElevation,
                    &elevation,
                    (uint)sizeof(TOKEN_ELEVATION),
                    &returned);
                return !ok || elevation.TokenIsElevated != 0;
            }
            finally
            {
                PInvoke.CloseHandle(token);
            }
        }
        finally
        {
            PInvoke.CloseHandle(process);
        }
    }

    public static PixelRect? TryGetExtendedFrameBounds(nint hwnd)
    {
        RECT rect;
        HRESULT hr = PInvoke.DwmGetWindowAttribute(
            (HWND)hwnd,
            DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS,
            &rect,
            (uint)sizeof(RECT));

        if (hr.Failed)
        {
            return TryGetWindowRect(hwnd);
        }

        return new PixelRect(rect.left, rect.top, rect.right, rect.bottom);
    }

    public static PixelRect? TryGetWindowRect(nint hwnd)
    {
        RECT rect;
        return PInvoke.GetWindowRect((HWND)hwnd, &rect)
            ? new PixelRect(rect.left, rect.top, rect.right, rect.bottom)
            : null;
    }

    public static uint GetWindowDpi(nint hwnd)
    {
        uint dpi = PInvoke.GetDpiForWindow((HWND)hwnd);
        return dpi == 0 ? DpiScale.BaselineDpi : dpi;
    }

    public static PixelRect GetMonitorWorkArea(nint hwnd)
    {
        HMONITOR monitor = PInvoke.MonitorFromWindow((HWND)hwnd, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        MONITORINFO info = new() { cbSize = (uint)sizeof(MONITORINFO) };
        if (PInvoke.GetMonitorInfo(monitor, &info))
        {
            RECT work = info.rcWork;
            return new PixelRect(work.left, work.top, work.right, work.bottom);
        }

        return new PixelRect(0, 0, 1920, 1040);
    }

    public static (int OffsetX, int OffsetY) GetMonitorWorkAreaOffset(nint hwnd)
    {
        HMONITOR monitor = PInvoke.MonitorFromWindow((HWND)hwnd, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        return ReadWorkAreaOffset(monitor);
    }

    public static (int OffsetX, int OffsetY) GetMonitorWorkAreaOffset(PixelRect rect)
    {
        RECT nativeRect = new() { left = rect.Left, top = rect.Top, right = rect.Right, bottom = rect.Bottom };
        HMONITOR monitor = PInvoke.MonitorFromRect(&nativeRect, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
        return ReadWorkAreaOffset(monitor);
    }

    private static (int OffsetX, int OffsetY) ReadWorkAreaOffset(HMONITOR monitor)
    {
        MONITORINFO info = new() { cbSize = (uint)sizeof(MONITORINFO) };
        if (PInvoke.GetMonitorInfo(monitor, &info))
        {
            return (info.rcWork.left - info.rcMonitor.left, info.rcWork.top - info.rcMonitor.top);
        }

        return (0, 0);
    }

    public static string GetWindowTitle(nint hwnd)
    {
        // For windows in another process, GetWindowTextW reads the cached caption without blocking.
        int length = PInvoke.GetWindowTextLength((HWND)hwnd);
        if (length <= 0)
        {
            return string.Empty;
        }

        char[] buffer = new char[length + 1];
        fixed (char* ptr = buffer)
        {
            int copied = PInvoke.GetWindowText((HWND)hwnd, ptr, buffer.Length);
            return copied > 0 ? new string(ptr, 0, copied) : string.Empty;
        }
    }

    public static bool IsWindowGroupable(nint hwnd, uint ownPid)
    {
        if (!IsWindowAlive(hwnd) || !IsWindowVisible(hwnd))
        {
            return false;
        }

        uint pid = 0;
        if (PInvoke.GetWindowThreadProcessId((HWND)hwnd, &pid) == 0 || pid == 0 || pid == ownPid)
        {
            return false;
        }

        int style = PInvoke.GetWindowLong((HWND)hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE);
        int exStyle = PInvoke.GetWindowLong((HWND)hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        bool isExcludedStyle = (style & (int)WINDOW_STYLE.WS_CHILD) != 0
            || (exStyle & (int)WINDOW_EX_STYLE.WS_EX_TOOLWINDOW) != 0
            || (exStyle & (int)WINDOW_EX_STYLE.WS_EX_TOPMOST) != 0;
        if (isExcludedStyle)
        {
            return false;
        }

        uint cloaked = 0;
        HRESULT hr = PInvoke.DwmGetWindowAttribute((HWND)hwnd, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(uint));
        if (hr.Succeeded && cloaked != 0)
        {
            return false;
        }

        return !IsWindowElevated(hwnd);
    }

    public static nint FindGroupableWindowAtPoint(int x, int y, nint excludedHwnd, uint ownPid)
    {
        HWND hit = PInvoke.WindowFromPoint(new System.Drawing.Point(x, y));
        if (hit.IsNull)
        {
            return 0;
        }

        HWND root = PInvoke.GetAncestor(hit, GET_ANCESTOR_FLAGS.GA_ROOT);
        nint candidate = root.IsNull ? (nint)hit.Value : (nint)root.Value;
        return candidate != excludedHwnd && IsWindowGroupable(candidate, ownPid) ? candidate : 0;
    }

    public static (uint GdiObjects, uint UserObjects) GetGuiResourceCounts(nint processHandle)
    {
        uint gdi = PInvoke.GetGuiResources((HANDLE)processHandle, GET_GUI_RESOURCES_FLAGS.GR_GDIOBJECTS);
        uint user = PInvoke.GetGuiResources((HANDLE)processHandle, GET_GUI_RESOURCES_FLAGS.GR_USEROBJECTS);
        return (gdi, user);
    }
}
