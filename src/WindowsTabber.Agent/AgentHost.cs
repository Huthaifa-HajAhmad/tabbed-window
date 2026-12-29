using WindowsTabber.Core;
using WindowsTabber.Platform;
using WindowsTabber.Strip;

namespace WindowsTabber.Agent;

/// <summary>
/// Wires the pure Core reducer, Platform Win32 adapters, drag/hover previews, auto-grouping,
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
    private readonly TabHoverPreviewWindow _hoverPreview = new();
    private readonly WindowLifecycleBridge _lifecycle;
    private readonly DragGroupingCoordinator _dragGrouping;
    private readonly AutoGroupingCoordinator _autoGrouping;
    private readonly AgentCommandExecutor _executor;
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private readonly Dictionary<Guid, ITabStrip> _strips = [];
    private readonly Dictionary<nint, WindowIdentity> _identities = [];

    private AppState _state;
    private StripVisualOptions _visualOptions;
    private IReadOnlyList<string> _excludedProcesses;
    private GroupingModifier _groupingModifier;
    private bool _isPaused;
    private (nint NarrowHwnd, nint WideHwnd, PixelRect NarrowBounds, PixelRect WideBounds)? _pendingDemoReset;
    private long _lastReconcileTickMs = Environment.TickCount64;
    private readonly bool _initialized;
    private bool _disposed;

    public AppState State => _state;
    public BackdropTier CurrentBackdropTier => _visualOptions.BackdropTier;
    public StripVisualOptions CurrentVisualOptions => _visualOptions;
    public bool IsPaused => _isPaused;
    public IReadOnlyDictionary<Guid, ITabStrip> Strips => _strips;
    public RecoveryJournal Journal => _journal;
    public event Action<Guid, PixelRect>? OverflowRequested;
    public event Action<Guid, WindowIdentity>? RenameTabRequested;
    public event Action<Guid>? AutoGroupRuleDisableRequested;
    public event Action? StateChanged;

    public AgentHost(
        InactiveWindowMode mode,
        BackdropTier backdropTier,
        string? journalPath = null,
        int stripGapDips = 0,
        IReadOnlyList<string>? excludedProcesses = null,
        GroupingModifier groupingModifier = GroupingModifier.Ctrl,
        bool enableVirtualDesktop = true,
        bool forceWarp = false,
        StripVisualOptions? visualOptions = null,
        bool autoGroupingEnabled = false,
        IReadOnlyList<AutoGroupingRule>? autoGroupingRules = null)
    {
        _dispatcher = new DispatcherQueueHost(forceWarp);
        try
        {
            _visualOptions = visualOptions ?? StripVisualOptions.Default with { BackdropTier = backdropTier };
            _excludedProcesses = excludedProcesses ?? ProcessExclusionMatcher.DefaultExcludedProcesses;
            _groupingModifier = groupingModifier;
            _journal = new RecoveryJournal(journalPath);
            _state = AppState.Create(mode, stripGapDips, StripGeometry.GetStripHeightDips(_visualOptions.TabStyle));
            _desktops = enableVirtualDesktop ? new VirtualDesktopManager() : null;
            _dropPreview = new DropPreviewWindow(_dispatcher);
            _coordinator = new PendingCoordinator(_windows, () => _state, Dispatch);
            _lifecycle = new WindowLifecycleBridge(_windows, _desktops, () => _state, () => _strips, Dispatch);
            _autoGrouping = new AutoGroupingCoordinator(_ownPid, () => _state, () => _excludedProcesses, () => _isPaused, _lifecycle.IsOnCurrentDesktop);
            _autoGrouping.UpdateConfig(autoGroupingEnabled, autoGroupingRules);
            _dragGrouping = new DragGroupingCoordinator(
                _ownPid, _dropPreview, () => _state, () => _strips,
                () => _excludedProcesses, () => _groupingModifier, () => _isPaused,
                _lifecycle.IsOnCurrentDesktop, (anchor, incoming, insertIndex) => AttachPair(anchor, incoming, activateIncoming: true, insertIndex));
            _executor = new AgentCommandExecutor(
                _dispatcher, _windows, _journal, _coordinator, _icons, _lifecycle,
                () => _visualOptions, _strips, () => _state, Dispatch,
                (gid, rect) => OverflowRequested?.Invoke(gid, rect),
                (win, gid) => _dragGrouping.RecordTearOffCooldown(win, gid),
                HandleTabContextAction);
            _monitor = new WinEventMonitor(OnWinEvent);
            _monitor.SetAutoGroupingHookEnabled(autoGroupingEnabled);
            _initialized = true;
        }
        catch { Dispose(); throw; }
    }

    public void RequestSwitch(Guid groupId, WindowIdentity target) => Dispatch(new SwitchTabRequested(groupId, target));
    public void ReorderTab(Guid groupId, WindowIdentity window, int newIndex) => Dispatch(new ReorderTabRequested(groupId, window, newIndex));
    public void SetTabPinned(Guid groupId, WindowIdentity window, bool isPinned) => Dispatch(new SetTabPinnedRequested(groupId, window, isPinned));
    public void SetTabCustomTitle(Guid groupId, WindowIdentity window, string? title) => Dispatch(new SetTabCustomTitleRequested(groupId, window, title));
    public void SetTabAccentColor(Guid groupId, WindowIdentity window, string? hex) => Dispatch(new SetTabAccentColorRequested(groupId, window, hex));
    public void ResetTabStyle(Guid groupId, WindowIdentity window) { SetTabCustomTitle(groupId, window, null); SetTabAccentColor(groupId, window, null); }
    public void DetachTab(Guid groupId, WindowIdentity window) { _autoGrouping.SuppressWindow(window); Dispatch(new DetachTabRequested(groupId, window)); }
    public void UngroupGroup(Guid groupId) { if (_state.FindGroupById(groupId) is { } g) { _autoGrouping.SuppressGroup(g); } Dispatch(new UngroupGroupRequested(groupId)); }
    public void UngroupAll() { foreach (TabGroup g in _state.Groups) { _autoGrouping.SuppressGroup(g); } Dispatch(new UngroupAllRequested()); }
    public void ToggleGroupMaximize(Guid groupId, PixelRect workArea, uint dpi) => Dispatch(new ToggleGroupMaximizeRequested(groupId, workArea, dpi));
    public void SetInactiveMode(InactiveWindowMode mode) => Dispatch(new InactiveModeChanged(mode));
    public void SetPaused(bool paused) { _isPaused = paused; if (paused) { _dragGrouping.HidePreview(); _hoverPreview.Hide(); } StateChanged?.Invoke(); }
    public bool IsGroupEligible(nint hwnd) => WindowEligibilityInspector.EvaluateEligibility(hwnd, _ownPid, _excludedProcesses).IsEligible;
    public bool IsOnCurrentDesktop(nint hwnd) => _lifecycle.IsOnCurrentDesktop(hwnd);
    public List<GroupableWindowInfo> GetGroupableCandidates(nint excludeHwnd) => WindowDropScanner.EnumerateGroupableWindows(excludeHwnd, _ownPid, _excludedProcesses, _lifecycle.IsOnCurrentDesktop);
    public void SetBackdropTier(BackdropTier tier) { _visualOptions = _visualOptions with { BackdropTier = tier }; foreach (ITabStrip strip in _strips.Values) { strip.ApplyVisualOptions(_visualOptions); } }

    public void ApplySettings(AppSettings settings)
    {
        _excludedProcesses = settings.ExcludedProcesses;
        _groupingModifier = settings.GroupingModifier;
        _visualOptions = new StripVisualOptions(settings.BackdropTier, settings.TabStyle, settings.TintOpacityPercent, settings.AccentColorHex, settings.HoverPreviewsEnabled);
        _autoGrouping.UpdateConfig(settings.AutoGroupingEnabled, settings.AutoGroupingRules);
        _monitor.SetAutoGroupingHookEnabled(settings.AutoGroupingEnabled);
        if (!settings.HoverPreviewsEnabled) { _hoverPreview.Hide(); }
        foreach (ITabStrip strip in _strips.Values) { strip.ApplyVisualOptions(_visualOptions); }
        SetInactiveMode(settings.InactiveMode);
        Dispatch(new StripGapChanged(settings.StripGapDips));
        Dispatch(new StripHeightChanged(StripGeometry.GetStripHeightDips(settings.TabStyle)));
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

    public void UndoAutoGroup(Guid groupId, WindowIdentity window, bool disableRule)
    {
        TabGroup? group = _state.FindGroupById(groupId);
        Guid? ruleId = group?.FindMember(window)?.AutoGroupedRuleId;
        _autoGrouping.SuppressWindow(window);
        Dispatch(new UndoAutoGroupRequested(groupId, window));
        if (disableRule && ruleId is { } rid) { AutoGroupRuleDisableRequested?.Invoke(rid); }
    }

    public void ResetDemoLayout(nint narrowActiveHwnd, nint wideInactiveHwnd, PixelRect narrowBounds, PixelRect wideBounds, InactiveWindowMode? newMode = null)
    {
        if (newMode is { } mode && mode != _state.InactiveMode) { Dispatch(new InactiveModeChanged(mode)); }
        TabGroup? group = _state.Groups.Count > 0 ? _state.Groups[0] : null;
        if (group is null) { return; }
        TabMember? narrow = group.Members.FirstOrDefault(m => m.Identity.Hwnd == narrowActiveHwnd);
        TabMember? wide = group.Members.FirstOrDefault(m => m.Identity.Hwnd == wideInactiveHwnd);
        if (narrow is null || wide is null) { return; }
        if (group.ActiveWindow.Hwnd != narrowActiveHwnd) { _pendingDemoReset = (narrowActiveHwnd, wideInactiveHwnd, narrowBounds, wideBounds); Dispatch(new SwitchTabRequested(group.Id, narrow.Identity)); return; }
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
        AgentHostV1Bridge.UpdateHoverPreview(_hoverPreview, _visualOptions.HoverPreviewsEnabled, _dragGrouping.HasActiveDrag, _state, _strips);
        long now = Environment.TickCount64;
        if (now - _lastReconcileTickMs >= ReconcileIntervalMs) { _lastReconcileTickMs = now; ReconcileGroups(); _lifecycle.SyncVirtualDesktops(); }
    }

    public void TryAutoGroupWindow(nint hwnd)
    {
        if (!_autoGrouping.IsEnabled || _isPaused || WindowInspector.TryGetIdentity(hwnd) is not { } id) { return; }
        if (_autoGrouping.FindMatch(hwnd, id) is not { } match) { return; }
        TabMember? anchor = BuildMember(match.AnchorHwnd);
        TabMember? incoming = BuildMember(hwnd);
        if (anchor is null || incoming is null) { return; }
        _identities[match.AnchorHwnd] = anchor.Identity; _identities[hwnd] = incoming.Identity;
        Dispatch(new AutoGroupWindowRequested(anchor, incoming, match.RuleId, match.RuleName));
        if (_state.FindGroupByWindow(incoming.Identity) is { } group) { _executor.ShowNotice(group.Id, $"Auto-grouped by \"{match.RuleName}\"", 2800); }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _monitor?.Dispose();
        _coordinator?.Clear();
        _hoverPreview?.Dispose();
        AgentHostHelpers.RestoreAllWindows(_windows, _state);
        foreach (ITabStrip strip in _strips.Values) { strip.Dispose(); }
        _strips.Clear();
        _dropPreview?.Dispose();
        _icons?.Dispose();
        _desktops?.Dispose();
        if (_initialized) { _journal?.Clear(); }
        _dispatcher?.Dispose();
    }

    private void HandleTabContextAction(Guid groupId, WindowIdentity id, TabContextAction action, string? arg) =>
        AgentHostV1Bridge.DispatchContextAction(this, _executor, groupId, id, action, arg, (g, w) => RenameTabRequested?.Invoke(g, w));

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
        if (!_identities.TryGetValue(hwnd, out WindowIdentity id)) { HandleUngroupedWinEvent(kind, hwnd); return; }
        if (kind != ObservedWinEventKind.Destroyed && WindowInspector.TryGetIdentity(hwnd) != id) { PruneAndDestroy(hwnd, id); return; }
        HandleGroupedWinEvent(kind, hwnd, id);
    }

    private void HandleUngroupedWinEvent(ObservedWinEventKind kind, nint hwnd)
    {
        if (kind == ObservedWinEventKind.ForegroundChanged) { _executor.RepairAllZOrders(); _lifecycle.SyncVirtualDesktops(); TryAutoGroupWindow(hwnd); StateChanged?.Invoke(); }
        else if (kind == ObservedWinEventKind.WindowShown) { TryAutoGroupWindow(hwnd); }
        else if (kind == ObservedWinEventKind.MoveSizeStart && !_isPaused && IsGroupEligible(hwnd) && WindowInspector.TryGetIdentity(hwnd) is { } s) { _dragGrouping.BeginDrag(hwnd, s); }
        else if (kind == ObservedWinEventKind.MoveSizeEnd && WindowInspector.TryGetIdentity(hwnd) is { } e) { _ = _dragGrouping.TryCompleteDrop(hwnd, e); }
        else if (kind == ObservedWinEventKind.Destroyed) { _dragGrouping.Cancel(hwnd); _autoGrouping.PruneWindow(hwnd); }
    }

    private void HandleGroupedWinEvent(ObservedWinEventKind kind, nint hwnd, WindowIdentity id)
    {
        switch (kind)
        {
            case ObservedWinEventKind.ForegroundChanged: _coordinator.OnForegroundObserved(id); Dispatch(new WindowActivated(id)); ApplyPendingDemoResetIfReady(); _executor.RepairAllZOrders(); break;
            case ObservedWinEventKind.MoveSizeStart: _hoverPreview.Hide(); _dragGrouping.BeginDrag(hwnd, id); Dispatch(new DragStarted(id)); break;
            case ObservedWinEventKind.MoveSizeEnd: HandleMoveSizeEnd(hwnd, id); break;
            case ObservedWinEventKind.MinimizeStart: if (!_lifecycle.ConsumeIfAgentMinimize(hwnd)) { Dispatch(new GroupMinimized(id)); } break;
            case ObservedWinEventKind.MinimizeEnd:
                bool managed = _coordinator.IsManaging(hwnd) || _lifecycle.ConsumeIfAgentRestore(hwnd);
                _coordinator.Tick();
                if (!managed && !WindowInspector.IsWindowMinimized(hwnd) && WindowInspector.TryGetExtendedFrameBounds(hwnd) is { } rb) { Dispatch(new GroupRestored(id, rb, WindowInspector.GetWindowDpi(hwnd), WindowInspector.GetMonitorWorkArea(hwnd))); }
                break;
            case ObservedWinEventKind.LocationChanged: HandleLocationChanged(hwnd, id); break;
            case ObservedWinEventKind.NameChanged: Dispatch(new TitleChanged(id, WindowInspector.GetWindowTitle(hwnd))); break;
            case ObservedWinEventKind.Destroyed: PruneAndDestroy(hwnd, id); break;
        }
    }

    private void HandleMoveSizeEnd(nint hwnd, WindowIdentity id)
    {
        if (_dragGrouping.TryCompleteDrop(hwnd, id)) { return; }
        if (WindowInspector.TryGetExtendedFrameBounds(hwnd) is { } bounds) { Dispatch(new DragEnded(id, bounds, WindowInspector.GetWindowDpi(hwnd), WindowInspector.GetMonitorWorkArea(hwnd))); }
    }

    private void HandleLocationChanged(nint hwnd, WindowIdentity id)
    {
        if (WindowInspector.IsWindowMinimized(hwnd) || _lifecycle.HandlePossibleNativeMaximize(hwnd, id)) { return; }
        if (WindowInspector.TryGetExtendedFrameBounds(hwnd) is not { } bounds || _windows.IsEchoedSelfMove(hwnd, bounds)) { return; }
        Dispatch(new WindowBoundsChanged(id, bounds, WindowInspector.GetWindowDpi(hwnd), WindowInspector.GetMonitorWorkArea(hwnd)));
    }

    private void PruneAndDestroy(nint hwnd, WindowIdentity id)
    {
        _dragGrouping.Cancel(hwnd); _autoGrouping.PruneWindow(hwnd); _identities.Remove(hwnd);
        _coordinator.PruneWindow(hwnd); _lifecycle.PruneWindow(hwnd); _windows.PruneWindow(hwnd);
        Dispatch(new WindowDestroyed(id));
    }

    private void ApplyPendingDemoResetIfReady()
    {
        if (_pendingDemoReset is not { } p || _state.Groups.Count == 0 || _state.Groups[0].ActiveWindow.Hwnd != p.NarrowHwnd) { return; }
        TabGroup group = _state.Groups[0]; TabMember? narrow = group.Members.FirstOrDefault(m => m.Identity.Hwnd == p.NarrowHwnd); TabMember? wide = group.Members.FirstOrDefault(m => m.Identity.Hwnd == p.WideHwnd);
        _pendingDemoReset = null;
        if (narrow is not null && wide is not null) { AgentHostHelpers.ApplyDemoBounds(_windows, _coordinator, _executor, _state, narrow.Identity, wide.Identity, p.NarrowBounds, p.WideBounds, Dispatch); }
    }

    private void ReconcileGroups()
    {
        foreach (WindowIdentity id in _state.Groups.SelectMany(g => g.Members).Select(m => m.Identity).Where(id => !WindowInspector.IsWindowAlive(id.Hwnd)).ToList()) { PruneAndDestroy(id.Hwnd, id); }
    }

    private void SyncTrackedPids()
    {
        HashSet<uint> pids = []; HashSet<nint> liveHwnds = [];
        foreach (TabGroup group in _state.Groups) { foreach (TabMember member in group.Members) { pids.Add(member.Identity.Pid); liveHwnds.Add(member.Identity.Hwnd); } }
        foreach (nint stale in _identities.Keys.Where(h => !liveHwnds.Contains(h)).ToList()) { _identities.Remove(stale); _coordinator.PruneWindow(stale); _lifecycle.PruneWindow(stale); _windows.PruneWindow(stale); }
        _monitor.SetTrackedPids(pids);
    }

    private TabMember? BuildMember(nint hwnd)
    {
        if (!IsGroupEligible(hwnd)) { return null; }
        WindowIdentity? id = WindowInspector.TryGetIdentity(hwnd); PixelRect? bounds = WindowInspector.TryGetExtendedFrameBounds(hwnd);
        return id is null || bounds is null ? null : new TabMember(id.Value, WindowInspector.GetWindowTitle(hwnd), bounds.Value, WindowInspector.GetWindowDpi(hwnd), WindowInspector.GetMonitorWorkArea(hwnd), WindowInspector.IsWindowMinimized(hwnd));
    }
}