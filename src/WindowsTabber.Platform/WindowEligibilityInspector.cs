using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.WindowsAndMessaging;
using WindowsTabber.Core;

namespace WindowsTabber.Platform;

public enum WindowExclusionReason
{
    None = 0,
    InvalidOrHidden = 1,
    OwnProcess = 2,
    ChildOrSpecialStyle = 3,
    OwnedWindow = 4,
    Cloaked = 5,
    Elevated = 6,
    ExcludedProcess = 7
}

public readonly record struct WindowEligibilityResult(
    bool IsEligible,
    WindowExclusionReason Reason,
    string? ProcessName);

public readonly record struct DropTargetCandidate(
    nint Hwnd,
    Guid? ExistingGroupId,
    bool IsRefused,
    WindowExclusionReason RefusedReason,
    PixelRect TargetBounds,
    uint TargetDpi,
    PixelRect TargetWorkArea);

public sealed record GroupableWindowInfo(
    WindowIdentity Identity,
    string Title,
    string ProcessName,
    PixelRect Bounds,
    uint Dpi,
    PixelRect WorkArea,
    string? ExecutablePath = null);

/// <summary>
/// Non-blocking eligibility, modal-dialog, input-state, and Z-order (front-to-back window stacking) checks.
/// Filters by cheap geometry and visibility before opening process tokens.
/// Skips owned popups (GW_OWNER) and cloaked windows (DWMWA_CLOAKED, hidden by Windows Shell/desktops).
/// </summary>
public static unsafe class WindowEligibilityInspector
{
    private const int VkControl = 0x11, VkMenu = 0x12, VkEscape = 0x1B, VkLButton = 0x01, VkRButton = 0x02;
    private static readonly HashSet<string> ShellInfrastructureClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow",
        "ForegroundStaging",
        "ApplicationManager_DesktopShellWindow"
    };

    public static bool IsHung(nint hwnd) => hwnd != 0 && PInvoke.IsHungAppWindow((HWND)hwnd);
    public static bool IsMaximized(nint hwnd) => hwnd != 0 && PInvoke.IsZoomed((HWND)hwnd);
    public static bool IsEscapeDown() => (PInvoke.GetAsyncKeyState(VkEscape) & 0x8000) != 0;

    public static bool IsPrimaryMouseButtonDown()
    {
        bool swapped = PInvoke.GetSystemMetrics(SYSTEM_METRICS_INDEX.SM_SWAPBUTTON) != 0;
        int button = swapped ? VkRButton : VkLButton;
        return (PInvoke.GetAsyncKeyState(button) & 0x8000) != 0;
    }

    public static bool IsModifierDown(GroupingModifier modifier) => modifier switch
    {
        GroupingModifier.None => true,
        GroupingModifier.Ctrl => (PInvoke.GetAsyncKeyState(VkControl) & 0x8000) != 0,
        GroupingModifier.Alt => (PInvoke.GetAsyncKeyState(VkMenu) & 0x8000) != 0,
        GroupingModifier.CtrlAlt => (PInvoke.GetAsyncKeyState(VkControl) & 0x8000) != 0
            && (PInvoke.GetAsyncKeyState(VkMenu) & 0x8000) != 0,
        _ => false
    };

    public static bool TryGetCursorPosition(out int x, out int y)
    {
        System.Drawing.Point point;
        if (PInvoke.GetCursorPos(&point))
        {
            x = point.X;
            y = point.Y;
            return true;
        }

        x = 0;
        y = 0;
        return false;
    }

    public static string? TryGetProcessPath(nint hwnd)
    {
        if (!WindowInspector.IsWindowAlive(hwnd)) { return null; }
        uint pid = 0;
        if (PInvoke.GetWindowThreadProcessId((HWND)hwnd, &pid) == 0 || pid == 0) { return null; }
        HANDLE process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process.IsNull) { return null; }
        try
        {
            char[] buffer = new char[512];
            uint size = (uint)buffer.Length;
            fixed (char* ptr = buffer)
            {
                return PInvoke.QueryFullProcessImageName(process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, ptr, &size)
                    ? new string(ptr, 0, (int)size)
                    : null;
            }
        }
        finally
        {
            PInvoke.CloseHandle(process);
        }
    }

    public static string? TryGetProcessName(nint hwnd)
    {
        string? path = TryGetProcessPath(hwnd);
        return string.IsNullOrEmpty(path) ? null : Path.GetFileName(path);
    }

    public static bool HasActiveModalDialog(nint ownerHwnd, out nint modalPopupHwnd)
    {
        modalPopupHwnd = 0;
        if (!WindowInspector.IsWindowAlive(ownerHwnd) || PInvoke.IsWindowEnabled((HWND)ownerHwnd))
        {
            return false;
        }

        HWND popup = PInvoke.GetLastActivePopup((HWND)ownerHwnd);
        if (popup.IsNull || (nint)popup.Value == ownerHwnd) { return true; }
        if (!PInvoke.IsWindowVisible(popup) || !PInvoke.IsWindowEnabled(popup) || IsCloaked((nint)popup.Value))
        {
            return true;
        }

        if (IsOwnedBy((nint)popup.Value, ownerHwnd))
        {
            modalPopupHwnd = (nint)popup.Value;
        }

        return true;
    }

    public static WindowEligibilityResult EvaluateEligibility(
        nint hwnd,
        uint ownPid,
        IReadOnlyList<string> excludedProcesses)
    {
        if (!WindowInspector.IsWindowAlive(hwnd) || !WindowInspector.IsWindowVisible(hwnd))
        {
            return new(false, WindowExclusionReason.InvalidOrHidden, null);
        }

        uint pid = 0;
        if (PInvoke.GetWindowThreadProcessId((HWND)hwnd, &pid) == 0 || pid == 0) { return new(false, WindowExclusionReason.InvalidOrHidden, null); }
        if (pid == ownPid) { return new(false, WindowExclusionReason.OwnProcess, null); }
        if (HasExcludedStyle(hwnd)) { return new(false, WindowExclusionReason.ChildOrSpecialStyle, null); }
        if (!PInvoke.GetWindow((HWND)hwnd, GET_WINDOW_CMD.GW_OWNER).IsNull) { return new(false, WindowExclusionReason.OwnedWindow, null); }
        if (IsCloaked(hwnd) || IsShellInfrastructureClass(hwnd)) { return new(false, WindowExclusionReason.Cloaked, null); }
        if (WindowInspector.TryGetExtendedFrameBounds(hwnd) is { } frame && (frame.Width <= 0 || frame.Height <= 0))
        {
            return new(false, WindowExclusionReason.InvalidOrHidden, null);
        }

        string? procName = TryGetProcessName(hwnd);
        // Check privilege isolation first so elevated excluded apps still report Elevated.
        if (WindowInspector.IsWindowElevated(hwnd))
        {
            return new(false, WindowExclusionReason.Elevated, procName);
        }

        if (ProcessExclusionMatcher.IsExcluded(procName, excludedProcesses))
        {
            return new(false, WindowExclusionReason.ExcludedProcess, procName);
        }

        return new(true, WindowExclusionReason.None, procName);
    }

    public static bool IsCloaked(nint hwnd)
    {
        uint cloaked = 0;
        HRESULT hr = PInvoke.DwmGetWindowAttribute((HWND)hwnd, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(uint));
        return hr.Succeeded && cloaked != 0;
    }

    public static bool IsShellInfrastructureClass(nint hwnd)
    {
        char[] buf = new char[128];
        fixed (char* ptr = buf)
        {
            int len = GetClassNameW(hwnd, ptr, buf.Length);
            return len > 0 && ShellInfrastructureClasses.Contains(new string(ptr, 0, len));
        }
    }

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(nint hWnd, char* lpClassName, int nMaxCount);

    private static bool HasExcludedStyle(nint hwnd)
    {
        int style = PInvoke.GetWindowLong((HWND)hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE);
        int exStyle = PInvoke.GetWindowLong((HWND)hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        return (style & (int)WINDOW_STYLE.WS_CHILD) != 0
            || (exStyle & (int)WINDOW_EX_STYLE.WS_EX_TOOLWINDOW) != 0
            || (exStyle & (int)WINDOW_EX_STYLE.WS_EX_TOPMOST) != 0;
    }

    private static bool IsOwnedBy(nint popup, nint expectedOwner)
    {
        nint cursor = popup;
        for (int depth = 0; depth < 8 && cursor != 0; depth++)
        {
            HWND owner = PInvoke.GetWindow((HWND)cursor, GET_WINDOW_CMD.GW_OWNER);
            if ((nint)owner.Value == expectedOwner) { return true; }
            cursor = (nint)owner.Value;
        }

        return false;
    }
}
