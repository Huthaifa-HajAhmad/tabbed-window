using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;
using WindowsTabber.Core;

namespace WindowsTabber.Platform;

/// <summary>
/// Issues non-blocking placement, Z-order, minimize, restore, and activation commands.
/// Uses SWP_ASYNCWINDOWPOS, SWP_NOOWNERZORDER, and ShowWindowAsync/WPF_ASYNCWINDOWPLACEMENT
/// so hung apps never stall the agent thread.
/// </summary>
public sealed unsafe class WindowController
{
    private const long EchoWindowMs = 500;
    private const int EchoTolerancePixels = 2;

    private readonly record struct FrameMargins(int Left, int Top, int Right, int Bottom);

    private readonly Dictionary<nint, (PixelRect Bounds, long ExpiresTickMs)> _pendingSelfMoves = [];
    private readonly Dictionary<(nint Hwnd, uint Dpi), FrameMargins> _cachedMargins = [];

    public void MoveWindowAsync(nint hwnd, PixelRect targetVisibleBounds)
    {
        if (!WindowInspector.IsWindowAlive(hwnd))
        {
            return;
        }

        PixelRect outer = ToOuterWindowRect(hwnd, targetVisibleBounds);
        RecordSelfMove(hwnd, targetVisibleBounds);
        PInvoke.SetWindowPos(
            (HWND)hwnd,
            HWND.Null,
            outer.Left,
            outer.Top,
            outer.Width,
            outer.Height,
            SET_WINDOW_POS_FLAGS.SWP_ASYNCWINDOWPOS
            | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
            | SET_WINDOW_POS_FLAGS.SWP_NOZORDER
            | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
    }

    public void StackBehindAsync(nint inactiveHwnd, nint activeHwnd, PixelRect targetVisibleBounds)
    {
        if (!WindowInspector.IsWindowAlive(inactiveHwnd) || !WindowInspector.IsWindowAlive(activeHwnd))
        {
            return;
        }

        PixelRect outer = ToOuterWindowRect(inactiveHwnd, targetVisibleBounds);
        RecordSelfMove(inactiveHwnd, targetVisibleBounds);
        PInvoke.SetWindowPos(
            (HWND)inactiveHwnd,
            (HWND)activeHwnd,
            outer.Left,
            outer.Top,
            outer.Width,
            outer.Height,
            SET_WINDOW_POS_FLAGS.SWP_ASYNCWINDOWPOS
            | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
            | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
    }

    public void MinimizeInactiveAsync(nint hwnd)
    {
        if (!WindowInspector.IsWindowAlive(hwnd))
        {
            return;
        }

        CacheMargins(hwnd);
        PInvoke.ShowWindowAsync((HWND)hwnd, SHOW_WINDOW_CMD.SW_SHOWMINNOACTIVE);
    }

    /// <summary>
    /// Restores a minimized window without activating it and pre-sets its normal rect
    /// using cached frame margins so it lands in place without stealing focus.
    /// </summary>
    public void RestoreNoActivateAsync(nint hwnd, PixelRect targetVisibleBounds)
    {
        if (!WindowInspector.IsWindowAlive(hwnd))
        {
            return;
        }

        WINDOWPLACEMENT placement = new() { length = (uint)sizeof(WINDOWPLACEMENT) };
        if (!PInvoke.GetWindowPlacement((HWND)hwnd, &placement))
        {
            PInvoke.ShowWindowAsync((HWND)hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
            return;
        }

        PixelRect outer = ToOuterWindowRect(hwnd, targetVisibleBounds);
        (int offX, int offY) = WindowInspector.GetMonitorWorkAreaOffset(outer);
        placement.flags |= WINDOWPLACEMENT_FLAGS.WPF_ASYNCWINDOWPLACEMENT;
        placement.showCmd = SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE;
        placement.rcNormalPosition = new RECT
        {
            left = outer.Left - offX,
            top = outer.Top - offY,
            right = outer.Right - offX,
            bottom = outer.Bottom - offY
        };
        RecordSelfMove(hwnd, targetVisibleBounds);
        _ = PInvoke.SetWindowPlacement((HWND)hwnd, &placement);
    }

    public bool RestoreFromMaximizeAsync(nint hwnd, out PixelRect? normalVisibleBounds)
    {
        normalVisibleBounds = null;
        if (!WindowInspector.IsWindowAlive(hwnd)) { return false; }

        WINDOWPLACEMENT placement = new() { length = (uint)sizeof(WINDOWPLACEMENT) };
        if (!PInvoke.GetWindowPlacement((HWND)hwnd, &placement)) { return false; }

        RECT workRect = placement.rcNormalPosition;
        PixelRect normalWorkRect = new(workRect.left, workRect.top, workRect.right, workRect.bottom);
        (int offX, int offY) = WindowInspector.GetMonitorWorkAreaOffset(normalWorkRect);
        PixelRect normalOuter = new(workRect.left + offX, workRect.top + offY, workRect.right + offX, workRect.bottom + offY);
        uint dpi = WindowInspector.GetWindowDpi(hwnd);
        normalVisibleBounds = _cachedMargins.TryGetValue((hwnd, dpi), out FrameMargins m)
            ? new PixelRect(normalOuter.Left + m.Left, normalOuter.Top + m.Top, normalOuter.Right - m.Right, normalOuter.Bottom - m.Bottom)
            : normalOuter;

        placement.flags |= WINDOWPLACEMENT_FLAGS.WPF_ASYNCWINDOWPLACEMENT;
        placement.showCmd = SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE;
        return PInvoke.SetWindowPlacement((HWND)hwnd, &placement);
    }

    public static void FlashWindowOnce(nint hwnd)
    {
        if (!WindowInspector.IsWindowAlive(hwnd)) { return; }
        FLASHWINFO info = new()
        {
            cbSize = (uint)sizeof(FLASHWINFO),
            hwnd = (HWND)hwnd,
            dwFlags = FLASHWINFO_FLAGS.FLASHW_CAPTION | FLASHWINFO_FLAGS.FLASHW_TRAY,
            uCount = 2,
            dwTimeout = 0
        };
        _ = PInvoke.FlashWindowEx(&info);
    }

    public static void ShowNoActivateAsync(nint hwnd)
    {
        if (WindowInspector.IsWindowAlive(hwnd))
        {
            PInvoke.ShowWindowAsync((HWND)hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        }
    }

    public static bool ActivateWindow(nint hwnd) =>
        WindowInspector.IsWindowAlive(hwnd) && PInvoke.SetForegroundWindow((HWND)hwnd);

    public static void PostCloseAsync(nint hwnd)
    {
        if (WindowInspector.IsWindowAlive(hwnd))
        {
            _ = PInvoke.PostMessage((HWND)hwnd, 0x0010, default, default); // WM_CLOSE
        }
    }

    public void PruneWindow(nint hwnd)
    {
        _pendingSelfMoves.Remove(hwnd);
        InvalidateMargins(hwnd);
    }

    public void InvalidateMargins(nint hwnd)
    {
        List<(nint Hwnd, uint Dpi)> stale = [.. _cachedMargins.Keys.Where(k => k.Hwnd == hwnd)];
        for (int i = 0; i < stale.Count; i++) { _cachedMargins.Remove(stale[i]); }
    }

    public void CacheMargins(nint hwnd)
    {
        if (WindowInspector.IsWindowMinimized(hwnd) || WindowEligibilityInspector.IsMaximized(hwnd))
        {
            return;
        }

        PixelRect? outerNow = WindowInspector.TryGetWindowRect(hwnd);
        PixelRect? visibleNow = WindowInspector.TryGetExtendedFrameBounds(hwnd);
        if (outerNow is not { } outer || visibleNow is not { } visible)
        {
            return;
        }

        uint dpi = WindowInspector.GetWindowDpi(hwnd);
        _cachedMargins[(hwnd, dpi)] = new FrameMargins(
            visible.Left - outer.Left,
            visible.Top - outer.Top,
            outer.Right - visible.Right,
            outer.Bottom - visible.Bottom);
    }

    public bool IsEchoedSelfMove(nint hwnd, PixelRect reportedVisibleBounds)
    {
        if (!_pendingSelfMoves.TryGetValue(hwnd, out (PixelRect Bounds, long ExpiresTickMs) entry))
        {
            return false;
        }

        if (Environment.TickCount64 > entry.ExpiresTickMs)
        {
            _pendingSelfMoves.Remove(hwnd);
            return false;
        }

        bool matches =
            Math.Abs(entry.Bounds.Left - reportedVisibleBounds.Left) <= EchoTolerancePixels
            && Math.Abs(entry.Bounds.Top - reportedVisibleBounds.Top) <= EchoTolerancePixels
            && Math.Abs(entry.Bounds.Right - reportedVisibleBounds.Right) <= EchoTolerancePixels
            && Math.Abs(entry.Bounds.Bottom - reportedVisibleBounds.Bottom) <= EchoTolerancePixels;
        if (matches)
        {
            _pendingSelfMoves.Remove(hwnd);
        }

        return matches;
    }

    private void RecordSelfMove(nint hwnd, PixelRect visibleBounds) =>
        _pendingSelfMoves[hwnd] = (visibleBounds, Environment.TickCount64 + EchoWindowMs);

    private PixelRect ToOuterWindowRect(nint hwnd, PixelRect desiredVisible)
    {
        if (!WindowInspector.IsWindowMinimized(hwnd) && !WindowEligibilityInspector.IsMaximized(hwnd))
        {
            CacheMargins(hwnd);
        }

        uint dpi = WindowInspector.GetWindowDpi(hwnd);
        if (!_cachedMargins.TryGetValue((hwnd, dpi), out FrameMargins m))
        {
            return desiredVisible;
        }

        return new PixelRect(
            desiredVisible.Left - m.Left,
            desiredVisible.Top - m.Top,
            desiredVisible.Right + m.Right,
            desiredVisible.Bottom + m.Bottom);
    }
}
