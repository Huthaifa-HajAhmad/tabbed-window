using WindowsTabber.Core;
using WindowsTabber.Platform;
using WindowsTabber.Strip;

namespace WindowsTabber.Agent;

/// <summary>
/// Wires the pure Core reducer, Platform Win32 adapters, drag-preview coordinator,
/// lifecycle bridge, icons, virtual desktops, and Composition tab strips on one STA thread.
/// </summary>
public sealed class AgentHost : IDisposable
{
    private const long ReconcileIntervalMs = 5000;

    private readonly DispatcherQueueHost _dispatcher;
    private readonly WindowController _windows = new();
    private readonly RecoveryJournal _journal;
    private readonly PendingCoordinator _coordinator;
    private readonly WinEventMonitor _monitor;
    private readonly AppIconExtractor _icons = new();
    private readonly VirtualDesktopManager? _desktops;
    private readonly DropPreviewWindow _dropPreview;
    private readonly WindowLifecycleBridge _lifecycle;
    private readonly DragGroupingCoordinator _dragGrouping;
    private readonly AgentCommandExecutor _executor;
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private readonly Dictionary<Guid, ITabStrip> _strips = [];
    private readonly Dictionary<nint, WindowIdentity> _identities = [];

    private AppState _state;
    private BackdropTier _backdropTier;
    private IReadOnlyList<string> _excludedProcesses;
    private GroupingModifier _groupingModifier;
    private bool _isPaused;
    private (nint NarrowHwnd, nint WideHwnd, PixelRect NarrowBounds, PixelRect WideBounds)? _pendingDemoReset;
    private long _lastReconcileTickMs = Environment.TickCount64;
    private readonly bool _initialized;
    private bool _disposed;

    public AppState State => _state;
    public BackdropTier CurrentBackdropTier => _backdropTier;
    public bool IsPaused => _isPaused;
    public IReadOnlyDictionary<Guid, ITabStrip> Strips => _strips;
    public RecoveryJournal Journal => _journal;
    public event Action<Guid, PixelRect>? OverflowRequested;
    public event Action? StateChanged;

    public AgentHost(
        InactiveWindowMode mode,
        BackdropTier backdropTier,
        string? journalPath = null,
        int stripGapDips = 0,
        IReadOnlyList<string>? excludedProcesses = null,
        GroupingModifier groupingModifier = GroupingModifier.Ctrl,
        bool enableVirtualDesktop = true,
        bool forceWarp = false)
    {
        _dispatcher = new DispatcherQueueHost(forceWarp);
        try
        {
            _backdropTier = backdropTier;
            _excludedProcesses = excludedProcesses ?? ProcessExclusionMatcher.DefaultExcludedProcesses;
            _groupingModifier = groupingModifier;
            _journal = new RecoveryJournal(journalPath);
            _state = AppState.Create(mode, stripGapDips);
            _desktops = enableVirtualDesktop ? new VirtualDesktopManager() : null;
            _dropPreview = new DropPreviewWindow(_dispatcher);
            _coordinator = new PendingCoordinator(_windows, () => _state, Dispatch);
            _lifecycle = new WindowLifecycleBridge(_windows, _desktops, () => _state, () => _strips, Dispatch);
            _dragGrouping = new DragGroupingCoordinator(
                _ownPid, _dropPreview, () => _state, () => _strips,
                () => _excludedProcesses, () => _groupingModifier, () => _isPaused,
                _lifecycle.IsOnCurrentDesktop, (anchor, incoming, insertIndex) => AttachPair(anchor, incoming, activateIncoming: true, insertIndex));
            _executor = new AgentCommandExecutor(
                _dispatcher, _windows, _journal, _coordinator, _icons, _lifecycle,
                () => _backdropTier, _strips, () => _state, Dispatch,
                (gid, rect) => OverflowRequested?.Invoke(gid, rect),
                (win, gid) => _dragGrouping.RecordTearOffCooldown(win, gid));
            _monitor = new WinEventMonitor(OnWinEvent);
            _initialized = true;
        }
        catch { Dispose(); throw; }
    }

    public void RequestSwitch(Guid groupId, WindowIdentity target) => Dispatch(new SwitchTabRequested(groupId, target));
    public void ReorderTab(Guid groupId, WindowIdentity window, int newIndex) => Dispatch(new ReorderTabRequested(groupId, window, newIndex));
    public void DetachTab(Guid groupId, WindowIdentity window) => Dispatch(new DetachTabRequested(groupId, window));
    public void UngroupGroup(Guid groupId) => Dispatch(new UngroupGroupRequested(groupId));
    public void UngroupAll() => Dispatch(new UngroupAllRequested());
    public void SetInactiveMode(InactiveWindowMode mode) => Dispatch(new InactiveModeChanged(mode));
    public void SetPaused(bool paused) { _isPaused = paused; if (paused) { _dragGrouping.HidePreview(); } StateChanged?.Invoke(); }
    public bool IsGroupEligible(nint hwnd) => WindowEligibilityInspector.EvaluateEligibility(hwnd, _ownPid, _excludedProcesses).IsEligible;
    public List<GroupableWindowInfo> GetGroupableCandidates(nint excludeHwnd) =>
        WindowDropScanner.EnumerateGroupableWindows(excludeHwnd, _ownPid, _excludedProcesses, _lifecycle.IsOnCurrentDesktop);

    public void SetBackdropTier(BackdropTier tier)
    {
        _backdropTier = tier;
        foreach (ITabStrip strip in _strips.Values) { strip.SetBackdropTier(tier); }
    }

    public void ApplySettings(AppSettings settings)
    {
        _excludedProcesses = settings.ExcludedProcesses;
        _groupingModifier = settings.GroupingModifier;
        SetBackdropTier(settings.BackdropTier);
        SetInactiveMode(settings.InactiveMode);
        Dispatch(new StripGapChanged(settings.StripGapDips));
    }

    public void AttachPair(nint anchorHwnd, nint incomingHwnd) => AttachPair(anchorHwnd, incomingHwnd, activateIncoming: false, insertIndex: null);
    public void AttachPair(nint anchorHwnd, nint incomingHwnd, bool activateIncoming, int? insertIndex = null)
    {
        TabMember? anchor = BuildMember(anchorHwnd);
        TabMember? incoming = BuildMember(incomingHwnd);
        if (anchor is null || incoming is null) { return; }
        _identities[anchorHwnd] = anchor.Identity; _identities[incomingHwnd] = incoming.Identity;
        Dispatch(new GroupWindowsRequested(anchor, incoming, activateIncoming, insertIndex));
    }
    public void RecoverFromJournal() => AgentHostHelpers.RecoverJournalGroups(_journal, _identities, IsGroupEligible, () => _state, Dispatch);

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
        AgentHostHelpers.ApplyDemoBounds(_windows, _coordinator, _executor, _state, narrow.Identity, wide.Identity, narrowBounds, wideBounds, Dispatch);
    }

    public void Tick()
    {
        _monitor.FlushPendingLocations();
        _coordinator.Tick();
        if (_dragGrouping.HasActiveDrag) { _dragGrouping.Poll(); }
        _ = _icons.DrainCompleted(_executor.OnIconReady);
        _executor.ClearExpiredNotices();
        _lifecycle.TickPendingAndHung();
        long now = Environment.TickCount64;
        if (now - _lastReconcileTickMs >= ReconcileIntervalMs)
        {
            _lastReconcileTickMs = now;
            ReconcileGroups();
            _lifecycle.SyncVirtualDesktops();
        }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _monitor?.Dispose();
        _coordinator?.Clear();
        AgentHostHelpers.RestoreAllWindows(_windows, _state);
        foreach (ITabStrip strip in _strips.Values) { strip.Dispose(); }
        _strips.Clear();
        _dropPreview?.Dispose();
        _icons?.Dispose();
        _desktops?.Dispose();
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
        StateChanged?.Invoke();
    }

    private void OnWinEvent(ObservedWinEventKind kind, nint hwnd)
    {
        if (!_identities.TryGetValue(hwnd, out WindowIdentity id))
        {
            HandleUngroupedWinEvent(kind, hwnd);
            return;
        }
        if (kind != ObservedWinEventKind.Destroyed && WindowInspector.TryGetIdentity(hwnd) != id)
        {
            PruneAndDestroy(hwnd, id);
            return;
        }
        HandleGroupedWinEvent(kind, hwnd, id);
    }

    private void HandleUngroupedWinEvent(ObservedWinEventKind kind, nint hwnd)
    {
        if (kind == ObservedWinEventKind.ForegroundChanged) { _executor.RepairAllZOrders(); _lifecycle.SyncVirtualDesktops(); StateChanged?.Invoke(); }
        else if (kind == ObservedWinEventKind.MoveSizeStart && !_isPaused && IsGroupEligible(hwnd) && WindowInspector.TryGetIdentity(hwnd) is { } startId) { _dragGrouping.BeginDrag(hwnd, startId); }
        else if (kind == ObservedWinEventKind.MoveSizeEnd && WindowInspector.TryGetIdentity(hwnd) is { } endId) { _ = _dragGrouping.TryCompleteDrop(hwnd, endId); }
        else if (kind == ObservedWinEventKind.Destroyed) { _dragGrouping.Cancel(hwnd); }
    }

    private void HandleGroupedWinEvent(ObservedWinEventKind kind, nint hwnd, WindowIdentity id)
    {
        switch (kind)
        {
            case ObservedWinEventKind.ForegroundChanged:
                _coordinator.OnForegroundObserved(id);
                Dispatch(new WindowActivated(id));
                ApplyPendingDemoResetIfReady();
                _executor.RepairAllZOrders();
                break;
            case ObservedWinEventKind.MoveSizeStart: _dragGrouping.BeginDrag(hwnd, id); Dispatch(new DragStarted(id)); break;
            case ObservedWinEventKind.MoveSizeEnd: HandleMoveSizeEnd(hwnd, id); break;
            case ObservedWinEventKind.MinimizeStart:
                if (!_lifecycle.ConsumeIfAgentMinimize(hwnd)) { Dispatch(new GroupMinimized(id)); }
                break;
            case ObservedWinEventKind.MinimizeEnd:
                bool managedByAgent = _coordinator.IsManaging(hwnd) || _lifecycle.ConsumeIfAgentRestore(hwnd);
                _coordinator.Tick();
                if (!managedByAgent && !WindowInspector.IsWindowMinimized(hwnd) && WindowInspector.TryGetExtendedFrameBounds(hwnd) is { } rb)
                { Dispatch(new GroupRestored(id, rb, WindowInspector.GetWindowDpi(hwnd), WindowInspector.GetMonitorWorkArea(hwnd))); }
                break;
            case ObservedWinEventKind.LocationChanged: HandleLocationChanged(hwnd, id); break;
            case ObservedWinEventKind.NameChanged: Dispatch(new TitleChanged(id, WindowInspector.GetWindowTitle(hwnd))); break;
            case ObservedWinEventKind.Destroyed: PruneAndDestroy(hwnd, id); break;
        }
    }

    private void HandleMoveSizeEnd(nint hwnd, WindowIdentity id)
    {
        if (_dragGrouping.TryCompleteDrop(hwnd, id)) { return; }
        if (WindowInspector.TryGetExtendedFrameBounds(hwnd) is { } bounds)
        {
            Dispatch(new DragEnded(id, bounds, WindowInspector.GetWindowDpi(hwnd), WindowInspector.GetMonitorWorkArea(hwnd)));
        }
    }

    private void HandleLocationChanged(nint hwnd, WindowIdentity id)
    {
        if (WindowInspector.IsWindowMinimized(hwnd)) { return; }
        if (_lifecycle.HandlePossibleNativeMaximize(hwnd, id)) { return; }
        if (WindowInspector.TryGetExtendedFrameBounds(hwnd) is not { } bounds || _windows.IsEchoedSelfMove(hwnd, bounds)) { return; }
        Dispatch(new WindowBoundsChanged(id, bounds, WindowInspector.GetWindowDpi(hwnd), WindowInspector.GetMonitorWorkArea(hwnd)));
    }

    private void PruneAndDestroy(nint hwnd, WindowIdentity id)
    {
        _dragGrouping.Cancel(hwnd);
        _identities.Remove(hwnd);
        _coordinator.PruneWindow(hwnd);
        _lifecycle.PruneWindow(hwnd);
        _windows.PruneWindow(hwnd);
        Dispatch(new WindowDestroyed(id));
    }

    private void ApplyPendingDemoResetIfReady()
    {
        if (_pendingDemoReset is not { } p || _state.Groups.Count == 0 || _state.Groups[0].ActiveWindow.Hwnd != p.NarrowHwnd) { return; }
        TabGroup group = _state.Groups[0];
        TabMember? narrow = group.Members.FirstOrDefault(m => m.Identity.Hwnd == p.NarrowHwnd);
        TabMember? wide = group.Members.FirstOrDefault(m => m.Identity.Hwnd == p.WideHwnd);
        _pendingDemoReset = null;
        if (narrow is not null && wide is not null) { AgentHostHelpers.ApplyDemoBounds(_windows, _coordinator, _executor, _state, narrow.Identity, wide.Identity, p.NarrowBounds, p.WideBounds, Dispatch); }
    }

    private void ReconcileGroups()
    {
        List<WindowIdentity> dead = [.. _state.Groups.SelectMany(g => g.Members).Select(m => m.Identity).Where(id => !WindowInspector.IsWindowAlive(id.Hwnd))];
        foreach (WindowIdentity id in dead) { PruneAndDestroy(id.Hwnd, id); }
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
            _identities.Remove(stale); _coordinator.PruneWindow(stale); _lifecycle.PruneWindow(stale); _windows.PruneWindow(stale);
        }
        _monitor.SetTrackedPids(pids);
    }

    private TabMember? BuildMember(nint hwnd)
    {
        if (!IsGroupEligible(hwnd)) { return null; }
        WindowIdentity? id = WindowInspector.TryGetIdentity(hwnd);
        PixelRect? bounds = WindowInspector.TryGetExtendedFrameBounds(hwnd);
        if (id is null || bounds is null) { return null; }
        return new TabMember(id.Value, WindowInspector.GetWindowTitle(hwnd), bounds.Value, WindowInspector.GetWindowDpi(hwnd), WindowInspector.GetMonitorWorkArea(hwnd), WindowInspector.IsWindowMinimized(hwnd));
    }
}
