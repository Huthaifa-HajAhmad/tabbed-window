using TabbedWindow.Core;
using TabbedWindow.Platform;

namespace TabbedWindow.Agent;

/// <summary>
/// Tracks asynchronous Win32 restore-behind (Mode B) and minimized tab switch (Mode C)
/// operations with a 750 ms deadline so cross-process placement never flashes or stalls.
/// </summary>
internal sealed class PendingCoordinator(
    WindowController windows,
    Func<AppState> getState,
    Action<WindowEvent> dispatch)
{
    private const long OperationDeadlineMs = 750;

    private enum SwitchStage { WaitingRestore, WaitingActivate }

    private sealed record PendingRestoreBehind(
        WindowIdentity Target,
        WindowIdentity Active,
        PixelRect Bounds,
        long DeadlineMs);

    private sealed record PendingSwitch(
        Guid GroupId,
        WindowIdentity Target,
        PixelRect Bounds,
        bool WasMinimized,
        SwitchStage Stage,
        long DeadlineMs);

    private readonly Dictionary<nint, PendingRestoreBehind> _restores = [];
    private readonly Dictionary<Guid, PendingSwitch> _switches = [];

    public bool IsManaging(nint hwnd) =>
        _restores.ContainsKey(hwnd) || _switches.Values.Any(s => s.Target.Hwnd == hwnd);

    public void BeginRestoreBehind(WindowIdentity target, WindowIdentity active, PixelRect bounds)
    {
        if (!WindowInspector.IsWindowMinimized(target.Hwnd))
        {
            windows.StackBehindAsync(target.Hwnd, active.Hwnd, bounds);
            return;
        }

        _restores[target.Hwnd] = new PendingRestoreBehind(target, active, bounds, Environment.TickCount64 + OperationDeadlineMs);
        windows.RestoreNoActivateAsync(target.Hwnd, bounds);
    }

    public void BeginSwitch(Guid groupId, WindowIdentity target, PixelRect activeBounds)
    {
        bool minimized = WindowInspector.IsWindowMinimized(target.Hwnd);
        long deadline = Environment.TickCount64 + OperationDeadlineMs;
        if (!minimized)
        {
            _switches[groupId] = new PendingSwitch(groupId, target, activeBounds, false, SwitchStage.WaitingActivate, deadline);
            _ = WindowController.ActivateWindow(target.Hwnd);
            return;
        }

        // Cancel any pending restore-behind for the same target window.
        _restores.Remove(target.Hwnd);
        _switches[groupId] = new PendingSwitch(groupId, target, activeBounds, true, SwitchStage.WaitingRestore, deadline);
        windows.RestoreNoActivateAsync(target.Hwnd, activeBounds);
    }

    public void OnForegroundObserved(WindowIdentity identity)
    {
        List<Guid> completed = [];
        foreach ((Guid groupId, PendingSwitch op) in _switches)
        {
            if (op.Target == identity) { completed.Add(groupId); }
        }

        foreach (Guid id in completed) { _switches.Remove(id); }
    }

    public void PruneWindow(nint hwnd)
    {
        _restores.Remove(hwnd);
        List<Guid> dead = [.. _switches.Where(kv => kv.Value.Target.Hwnd == hwnd).Select(kv => kv.Key)];
        foreach (Guid id in dead) { _switches.Remove(id); }
    }

    public void Clear()
    {
        _restores.Clear();
        _switches.Clear();
    }

    public void Tick()
    {
        long now = Environment.TickCount64;
        TickRestores(now);
        TickSwitches(now);
    }

    private void TickRestores(long now)
    {
        if (_restores.Count == 0) { return; }
        List<nint> done = [];
        foreach ((nint hwnd, PendingRestoreBehind op) in _restores)
        {
            if (WindowInspector.TryGetIdentity(hwnd) != op.Target || now >= op.DeadlineMs)
            {
                done.Add(hwnd);
                continue;
            }

            if (!WindowInspector.IsWindowMinimized(hwnd))
            {
                if (op.Target == op.Active) { windows.MoveWindowAsync(op.Target.Hwnd, op.Bounds); }
                else if (WindowInspector.TryGetIdentity(op.Active.Hwnd) == op.Active)
                {
                    windows.StackBehindAsync(op.Target.Hwnd, op.Active.Hwnd, op.Bounds);
                }

                done.Add(hwnd);
            }
        }

        foreach (nint hwnd in done) { _restores.Remove(hwnd); }
    }

    private void TickSwitches(long now)
    {
        if (_switches.Count == 0) { return; }
        List<Guid> done = [];
        List<(Guid GroupId, PendingSwitch Next)> advance = [];
        nint foreground = WindowInspector.GetForegroundHwnd();

        foreach ((Guid groupId, PendingSwitch op) in _switches)
        {
            if (WindowInspector.TryGetIdentity(op.Target.Hwnd) != op.Target)
            {
                done.Add(groupId);
                dispatch(new TabActivationFailed(groupId, op.Target));
                continue;
            }

            if (op.Stage == SwitchStage.WaitingRestore && !WindowInspector.IsWindowMinimized(op.Target.Hwnd))
            {
                // Window is now restored: align its visible bounds once, then request foreground focus.
                windows.MoveWindowAsync(op.Target.Hwnd, op.Bounds);
                _ = WindowController.ActivateWindow(op.Target.Hwnd);
                advance.Add((groupId, op with { Stage = SwitchStage.WaitingActivate }));
                continue;
            }

            if (op.Stage == SwitchStage.WaitingActivate && foreground == op.Target.Hwnd)
            {
                done.Add(groupId);
                dispatch(new WindowActivated(op.Target));
                continue;
            }

            if (now >= op.DeadlineMs)
            {
                done.Add(groupId);
                if (op.WasMinimized && getState().InactiveMode == InactiveWindowMode.AlwaysMinimized)
                {
                    windows.MinimizeInactiveAsync(op.Target.Hwnd);
                }

                dispatch(new TabActivationFailed(groupId, op.Target));
            }
        }

        foreach ((Guid groupId, PendingSwitch next) in advance) { _switches[groupId] = next; }
        foreach (Guid id in done) { _switches.Remove(id); }
    }
}
