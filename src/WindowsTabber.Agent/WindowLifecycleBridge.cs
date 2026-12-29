using WindowsTabber.Core;
using WindowsTabber.Platform;
using WindowsTabber.Strip;

namespace WindowsTabber.Agent;

/// <summary>
/// Tracks agent-initiated minimizes, native maximize interception, modal-dialog states,
/// virtual desktop visibility, and periodic hung-app responsiveness for active groups.
/// </summary>
internal sealed class WindowLifecycleBridge
{
    private const long SelfMinimizeSuppressMs = 1500;
    private const long NativeMaxDeadlineMs = 1000;
    private const long HungPollIntervalMs = 1000;

    private readonly WindowController _windows;
    private readonly VirtualDesktopManager? _desktops;
    private readonly Func<AppState> _getState;
    private readonly Func<Dictionary<Guid, ITabStrip>> _getStrips;
    private readonly Action<WindowEvent> _dispatch;

    private readonly Dictionary<nint, long> _selfMinimizes = [];
    private readonly Dictionary<nint, long> _selfRestores = [];
    private readonly Dictionary<nint, (WindowIdentity Id, PixelRect NormalBounds, long DeadlineMs)> _pendingNativeMax = [];
    private long _lastHungPollMs = Environment.TickCount64;

    public WindowLifecycleBridge(
        WindowController windows,
        VirtualDesktopManager? desktops,
        Func<AppState> getState,
        Func<Dictionary<Guid, ITabStrip>> getStrips,
        Action<WindowEvent> dispatch)
    {
        _windows = windows;
        _desktops = desktops;
        _getState = getState;
        _getStrips = getStrips;
        _dispatch = dispatch;
    }

    public void MarkAgentMinimize(nint hwnd) =>
        _selfMinimizes[hwnd] = Environment.TickCount64 + SelfMinimizeSuppressMs;

    public bool ConsumeIfAgentMinimize(nint hwnd)
    {
        if (!_selfMinimizes.TryGetValue(hwnd, out long expires)) { return false; }
        _selfMinimizes.Remove(hwnd);
        return Environment.TickCount64 <= expires;
    }

    public void MarkAgentRestore(nint hwnd) =>
        _selfRestores[hwnd] = Environment.TickCount64 + SelfMinimizeSuppressMs;

    public bool ConsumeIfAgentRestore(nint hwnd)
    {
        if (!_selfRestores.TryGetValue(hwnd, out long expires)) { return false; }
        _selfRestores.Remove(hwnd);
        return Environment.TickCount64 <= expires;
    }

    public void PruneWindow(nint hwnd)
    {
        _selfMinimizes.Remove(hwnd);
        _selfRestores.Remove(hwnd);
        _pendingNativeMax.Remove(hwnd);
    }

    public bool HandlePossibleNativeMaximize(nint hwnd, WindowIdentity id)
    {
        TabGroup? group = _getState().FindGroupByWindow(id);
        if (group is null || group.ActiveWindow != id || group.IsMinimizedHidden || group.DisplayMode == GroupDisplayMode.FullscreenHidden)
        {
            return false;
        }

        if (_pendingNativeMax.TryGetValue(hwnd, out (WindowIdentity Id, PixelRect NormalBounds, long DeadlineMs) pending))
        {
            if (Environment.TickCount64 >= pending.DeadlineMs) { _pendingNativeMax.Remove(hwnd); return false; }
            if (WindowEligibilityInspector.IsMaximized(hwnd)) { return true; }
            _pendingNativeMax.Remove(hwnd);
            _windows.InvalidateMargins(hwnd);
            _dispatch(new NativeMaximizeObserved(id, pending.NormalBounds, WindowInspector.GetMonitorWorkArea(hwnd), WindowInspector.GetWindowDpi(hwnd)));
            return true;
        }

        if (!WindowEligibilityInspector.IsMaximized(hwnd)) { return false; }
        if (!_windows.RestoreFromMaximizeAsync(hwnd, out PixelRect? normalBounds) || normalBounds is null) { return false; }
        _pendingNativeMax[hwnd] = (id, normalBounds.Value, Environment.TickCount64 + NativeMaxDeadlineMs);
        return true;
    }

    public void TickPendingAndHung()
    {
        CompletePendingNativeMaximizes();
        long now = Environment.TickCount64;
        if (_getState().Groups.Count == 0 || now - _lastHungPollMs < HungPollIntervalMs) { return; }
        _lastHungPollMs = now;
        SyncHungStates();
        SyncModalStates();
    }

    public void SyncModalStates()
    {
        foreach (TabGroup group in _getState().Groups)
        {
            bool blocked = WindowEligibilityInspector.HasActiveModalDialog(group.ActiveWindow.Hwnd, out _);
            if (blocked != group.IsModalBlocked)
            {
                _dispatch(new ModalStateChanged(group.ActiveWindow, blocked));
            }
        }
    }

    public void SyncVirtualDesktops()
    {
        if (_desktops is not { IsAvailable: true }) { return; }
        Dictionary<Guid, ITabStrip> strips = _getStrips();
        foreach (TabGroup group in _getState().Groups)
        {
            if (_desktops.IsWindowOnCurrentDesktop(group.ActiveWindow.Hwnd) is not { } onCurrent)
            {
                continue;
            }

            if ((!onCurrent) != group.IsDesktopHidden)
            {
                _dispatch(new VirtualDesktopVisibilityChanged(group.Id, onCurrent));
            }
            if (onCurrent && strips.TryGetValue(group.Id, out ITabStrip? strip)
                && _desktops.TryGetWindowDesktopId(group.ActiveWindow.Hwnd) is { } desktopId
                && _desktops.TryGetWindowDesktopId(strip.Hwnd) != desktopId)
            {
                _ = _desktops.TryMoveWindowToDesktop(strip.Hwnd, desktopId);
            }
        }
    }

    public bool IsOnCurrentDesktop(nint hwnd) =>
        _desktops is not { IsAvailable: true } || (_desktops.IsWindowOnCurrentDesktop(hwnd) ?? true);

    private void CompletePendingNativeMaximizes()
    {
        if (_pendingNativeMax.Count == 0) { return; }
        long now = Environment.TickCount64;
        List<nint> finished = [];
        foreach ((nint hwnd, (WindowIdentity id, PixelRect normal, long deadlineMs)) in _pendingNativeMax)
        {
            if (WindowInspector.TryGetIdentity(hwnd) != id || now >= deadlineMs) { finished.Add(hwnd); continue; }
            if (!WindowEligibilityInspector.IsMaximized(hwnd))
            {
                finished.Add(hwnd);
                _windows.InvalidateMargins(hwnd);
                _dispatch(new NativeMaximizeObserved(id, normal, WindowInspector.GetMonitorWorkArea(hwnd), WindowInspector.GetWindowDpi(hwnd)));
            }
        }

        for (int i = 0; i < finished.Count; i++) { _pendingNativeMax.Remove(finished[i]); }
    }

    private void SyncHungStates()
    {
        foreach (TabGroup group in _getState().Groups)
        {
            foreach (TabMember member in group.Members)
            {
                bool hung = WindowEligibilityInspector.IsHung(member.Identity.Hwnd);
                if (hung != member.IsUnresponsive)
                {
                    _dispatch(new WindowResponsivenessChanged(member.Identity, hung));
                }
            }
        }
    }
}
