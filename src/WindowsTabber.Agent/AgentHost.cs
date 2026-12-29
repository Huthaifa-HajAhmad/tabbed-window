using WindowsTabber.Core;
using WindowsTabber.Platform;
using WindowsTabber.Strip;

namespace WindowsTabber.Agent;

/// <summary>
/// Wires the pure Core reducer, Platform Win32 adapter, PendingCoordinator,
/// and Composition tab strips on a single UI thread. Safe to dispose on clean exit.
/// </summary>
public sealed class AgentHost : IDisposable
{
    private const long ReconcileIntervalMs = 5000;

    private readonly DispatcherQueueHost _dispatcher;
    private readonly WindowController _windows = new();
    private readonly RecoveryJournal _journal;
    private readonly PendingCoordinator _coordinator;
    private readonly WinEventMonitor _monitor;
    private readonly AgentCommandExecutor _executor;
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private readonly Dictionary<Guid, ITabStrip> _strips = [];
    private readonly Dictionary<nint, WindowIdentity> _identities = [];

    private AppState _state;
    private BackdropTier _backdropTier;
    private (nint NarrowHwnd, nint WideHwnd, PixelRect NarrowBounds, PixelRect WideBounds)? _pendingDemoReset;
    private long _lastReconcileTickMs = Environment.TickCount64;
    private readonly bool _initialized;
    private bool _disposed;

    public AppState State => _state;
    public BackdropTier CurrentBackdropTier => _backdropTier;
    public IReadOnlyDictionary<Guid, ITabStrip> Strips => _strips;
    public RecoveryJournal Journal => _journal;

    public AgentHost(InactiveWindowMode mode, BackdropTier backdropTier, string? journalPath = null)
    {
        _dispatcher = new DispatcherQueueHost();
        try
        {
            _backdropTier = backdropTier;
            _journal = new RecoveryJournal(journalPath);
            _state = AppState.Create(mode);
            _coordinator = new PendingCoordinator(_windows, () => _state, Dispatch);
            _executor = new AgentCommandExecutor(_dispatcher, _windows, _journal, _coordinator, () => _backdropTier, _strips, () => _state, Dispatch);
            _monitor = new WinEventMonitor(OnWinEvent);
            _initialized = true;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void RequestSwitch(Guid groupId, WindowIdentity target) =>
        Dispatch(new SwitchTabRequested(groupId, target));

    public void SetInactiveMode(InactiveWindowMode mode) =>
        Dispatch(new InactiveModeChanged(mode));

    public void SetBackdropTier(BackdropTier tier)
    {
        _backdropTier = tier;
        foreach (ITabStrip strip in _strips.Values)
        {
            strip.SetBackdropTier(tier);
        }
    }

    public void ResetDemoLayout(nint narrowActiveHwnd, nint wideInactiveHwnd, PixelRect narrowBounds, PixelRect wideBounds, InactiveWindowMode? newMode = null)
    {
        if (newMode is { } mode && mode != _state.InactiveMode) { Dispatch(new InactiveModeChanged(mode)); }
        TabGroup? group = _state.Groups.Count > 0 ? _state.Groups[0] : null;
        if (group is null) { return; }
        TabMember? narrow = group.Members.FirstOrDefault(m => m.Identity.Hwnd == narrowActiveHwnd);
        TabMember? wide = group.Members.FirstOrDefault(m => m.Identity.Hwnd == wideInactiveHwnd);
        if (narrow is null || wide is null) { return; }

        if (group.ActiveWindow.Hwnd != narrowActiveHwnd)
        {
            _pendingDemoReset = (narrowActiveHwnd, wideInactiveHwnd, narrowBounds, wideBounds);
            Dispatch(new SwitchTabRequested(group.Id, narrow.Identity));
            return;
        }

        _pendingDemoReset = null;
        ApplyDemoBounds(narrow.Identity, wide.Identity, narrowBounds, wideBounds);
    }

    private void ApplyDemoBounds(WindowIdentity narrowId, WindowIdentity wideId, PixelRect narrowBounds, PixelRect wideBounds)
    {
        _windows.MoveWindowAsync(narrowId.Hwnd, narrowBounds);
        if (_state.InactiveMode != InactiveWindowMode.AlwaysMinimized) { _coordinator.BeginRestoreBehind(wideId, narrowId, wideBounds); }
        Dispatch(new WindowBoundsChanged(narrowId, narrowBounds, WindowInspector.GetWindowDpi(narrowId.Hwnd), WindowInspector.GetMonitorWorkArea(narrowId.Hwnd)));
        _executor.RepairAllZOrders();
    }

    private void ApplyPendingDemoResetIfReady()
    {
        if (_pendingDemoReset is not { } p || _state.Groups.Count == 0 || _state.Groups[0].ActiveWindow.Hwnd != p.NarrowHwnd) { return; }
        TabGroup group = _state.Groups[0];
        TabMember? narrow = group.Members.FirstOrDefault(m => m.Identity.Hwnd == p.NarrowHwnd);
        TabMember? wide = group.Members.FirstOrDefault(m => m.Identity.Hwnd == p.WideHwnd);
        _pendingDemoReset = null;
        if (narrow is not null && wide is not null) { ApplyDemoBounds(narrow.Identity, wide.Identity, p.NarrowBounds, p.WideBounds); }
    }

    public void AttachPair(nint anchorHwnd, nint incomingHwnd)
    {
        TabMember? anchor = BuildMember(anchorHwnd);
        TabMember? incoming = BuildMember(incomingHwnd);
        if (anchor is null || incoming is null) { return; }
        _identities[anchorHwnd] = anchor.Identity;
        _identities[incomingHwnd] = incoming.Identity;
        Dispatch(new GroupWindowsRequested(anchor, incoming));
    }

    public void RecoverFromJournal()
    {
        JournalDocument? doc = _journal.TryLoad();
        if (doc is null || doc.Groups.Count == 0) { return; }
        IReadOnlyList<JournalGroupEntry> liveGroups = RecoveryJournal.ReconcileLiveGroups(doc, WindowInspector.TryGetIdentity);
        foreach (JournalGroupEntry group in liveGroups)
        {
            JournalMemberEntry active = group.Members.FirstOrDefault(m => m.IsActive) ?? group.Members[0];
            WindowIdentity activeId = active.ToIdentity();
            if (WindowInspector.TryGetIdentity(activeId.Hwnd) != activeId) { continue; }
            foreach (JournalMemberEntry other in group.Members)
            {
                WindowIdentity otherId = other.ToIdentity();
                if (otherId.Hwnd != activeId.Hwnd && WindowInspector.TryGetIdentity(otherId.Hwnd) == otherId)
                {
                    AttachPair(activeId.Hwnd, otherId.Hwnd);
                }
            }
            if (group.IsGroupMaximized && _state.FindGroupByWindow(activeId) is { } recovered)
            {
                TabMember m = recovered.ActiveMember;
                Dispatch(new ToggleGroupMaximizeRequested(recovered.Id, m.WorkArea, m.Dpi));
            }
        }
        _journal.Save(_state.Groups);
    }

    public void Tick()
    {
        _monitor.FlushPendingLocations();
        _coordinator.Tick();
        long now = Environment.TickCount64;
        if (now - _lastReconcileTickMs >= ReconcileIntervalMs)
        {
            _lastReconcileTickMs = now;
            ReconcileGroups();
        }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _monitor?.Dispose();
        _coordinator?.Clear();
        if (_state is not null)
        {
            foreach (TabGroup group in _state.Groups)
            {
                foreach (TabMember member in group.Members)
                {
                    if (member.IsMinimized) { WindowController.ShowNoActivateAsync(member.Identity.Hwnd); }
                }
                if (group.DisplayMode == GroupDisplayMode.GroupMaximized && group.SavedRestoreRect is { } saved)
                {
                    _windows.MoveWindowAsync(group.ActiveWindow.Hwnd, saved);
                }
            }
        }
        foreach (ITabStrip strip in _strips.Values) { strip.Dispose(); }
        _strips.Clear();
        if (_initialized) { _journal?.Clear(); }
        _dispatcher?.Dispose();
    }

    private void Dispatch(WindowEvent evt)
    {
        if (evt is TabActivationFailed f && _state.Groups.Count > 0 && f.GroupId == _state.Groups[0].Id) { _pendingDemoReset = null; }
        ReduceResult result = GroupReducer.Reduce(_state, evt);
        _state = result.State;
        for (int i = 0; i < result.Commands.Count; i++) { _executor.Execute(result.Commands[i]); }
        SyncTrackedPids();
    }

    private void OnWinEvent(ObservedWinEventKind kind, nint hwnd)
    {
        if (!_identities.TryGetValue(hwnd, out WindowIdentity id))
        {
            if (kind == ObservedWinEventKind.ForegroundChanged) { _executor.RepairAllZOrders(); }
            else if (kind == ObservedWinEventKind.MoveSizeEnd && WindowInspector.IsControlKeyDown()) { TryGroupOnCtrlDrop(hwnd); }
            return;
        }

        if (kind != ObservedWinEventKind.Destroyed && WindowInspector.TryGetIdentity(hwnd) != id)
        {
            _identities.Remove(hwnd); _coordinator.PruneWindow(hwnd); _windows.PruneWindow(hwnd);
            Dispatch(new WindowDestroyed(id));
            return;
        }

        switch (kind)
        {
            case ObservedWinEventKind.ForegroundChanged:
                _coordinator.OnForegroundObserved(id);
                Dispatch(new WindowActivated(id));
                ApplyPendingDemoResetIfReady();
                _executor.RepairAllZOrders();
                break;
            case ObservedWinEventKind.MoveSizeStart: Dispatch(new DragStarted(id)); break;
            case ObservedWinEventKind.MoveSizeEnd: HandleMoveSizeEnd(hwnd, id); break;
            case ObservedWinEventKind.MinimizeEnd: _coordinator.Tick(); break;
            case ObservedWinEventKind.LocationChanged: HandleLocationChanged(hwnd, id); break;
            case ObservedWinEventKind.NameChanged: Dispatch(new TitleChanged(id, WindowInspector.GetWindowTitle(hwnd))); break;
            case ObservedWinEventKind.Destroyed:
                _identities.Remove(hwnd); _coordinator.PruneWindow(hwnd); _windows.PruneWindow(hwnd);
                Dispatch(new WindowDestroyed(id));
                break;
        }
    }

    private void HandleMoveSizeEnd(nint hwnd, WindowIdentity id)
    {
        if (WindowInspector.IsControlKeyDown() && TryGroupOnCtrlDrop(hwnd)) { return; }
        if (WindowInspector.TryGetExtendedFrameBounds(hwnd) is { } bounds)
        {
            Dispatch(new DragEnded(id, bounds, WindowInspector.GetWindowDpi(hwnd), WindowInspector.GetMonitorWorkArea(hwnd)));
        }
    }

    private void HandleLocationChanged(nint hwnd, WindowIdentity id)
    {
        if (WindowInspector.IsWindowMinimized(hwnd) || WindowInspector.TryGetExtendedFrameBounds(hwnd) is not { } bounds) { return; }
        if (_windows.IsEchoedSelfMove(hwnd, bounds)) { return; }
        Dispatch(new WindowBoundsChanged(id, bounds, WindowInspector.GetWindowDpi(hwnd), WindowInspector.GetMonitorWorkArea(hwnd)));
    }

    private bool TryGroupOnCtrlDrop(nint draggedHwnd)
    {
        (int x, int y) = WindowInspector.GetCursorPosition();
        nint targetHwnd = WindowInspector.FindGroupableWindowAtPoint(x, y, draggedHwnd, _ownPid);
        if (targetHwnd == 0 || !WindowInspector.IsWindowGroupable(draggedHwnd, _ownPid)) { return false; }
        if (WindowInspector.TryGetExtendedFrameBounds(targetHwnd) is not { } targetBounds) { return false; }
        if (!StripGeometry.IsDropInTopZone(targetBounds, x, y, WindowInspector.GetWindowDpi(targetHwnd))) { return false; }
        AttachPair(targetHwnd, draggedHwnd);
        return true;
    }

    private void ReconcileGroups()
    {
        List<WindowIdentity> dead = [.. _state.Groups.SelectMany(g => g.Members).Select(m => m.Identity).Where(id => !WindowInspector.IsWindowAlive(id.Hwnd))];
        foreach (WindowIdentity id in dead)
        {
            _identities.Remove(id.Hwnd); _coordinator.PruneWindow(id.Hwnd); _windows.PruneWindow(id.Hwnd);
            Dispatch(new WindowDestroyed(id));
        }
    }

    private void SyncTrackedPids()
    {
        HashSet<uint> pids = [];
        HashSet<nint> liveHwnds = [];
        foreach (TabGroup group in _state.Groups)
        {
            foreach (TabMember member in group.Members) { pids.Add(member.Identity.Pid); liveHwnds.Add(member.Identity.Hwnd); }
        }
        foreach (nint stale in _identities.Keys.Where(h => !liveHwnds.Contains(h)).ToList())
        {
            _identities.Remove(stale); _coordinator.PruneWindow(stale); _windows.PruneWindow(stale);
        }
        _monitor.SetTrackedPids(pids);
    }

    private TabMember? BuildMember(nint hwnd)
    {
        if (!WindowInspector.IsWindowGroupable(hwnd, _ownPid)) { return null; }
        WindowIdentity? id = WindowInspector.TryGetIdentity(hwnd);
        PixelRect? bounds = WindowInspector.TryGetExtendedFrameBounds(hwnd);
        if (id is null || bounds is null) { return null; }
        return new TabMember(id.Value, WindowInspector.GetWindowTitle(hwnd), bounds.Value, WindowInspector.GetWindowDpi(hwnd), WindowInspector.GetMonitorWorkArea(hwnd), WindowInspector.IsWindowMinimized(hwnd));
    }
}
