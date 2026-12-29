using System.Diagnostics;
using WindowsTabber.Core;
using WindowsTabber.Platform;

namespace WindowsTabber.Agent;

/// <summary>
/// Saves active groups as named workspaces and restores them safely:
/// matches open windows first, launches checked missing executables (non-elevated/non-excluded),
/// and tracks pending launched PIDs non-blockingly without touching unrelated windows.
/// </summary>
internal sealed class WorkspaceRestoreCoordinator
{
    private const long LaunchDeadlineMs = 6000;

    private sealed class RestoreBatchState
    {
        public Guid GroupId;
        public WindowIdentity AnchorIdentity;
        public WorkspaceTabEntry? AnchorEntry;
        public bool AnchorMakeActive;
        public bool WantsGroupMaximized;
        public PixelRect? SavedRestoreRect;
    }

    private sealed record PendingLaunch(int Pid, long StartTicksUtc, RestoreBatchState Batch, WorkspaceTabEntry Entry, bool MakeActive, long DeadlineMs);

    private readonly WorkspaceStore _store;
    private readonly uint _ownPid;
    private readonly Func<AppState> _getState;
    private readonly Func<IReadOnlyList<string>> _getExcluded;
    private readonly Func<nint, bool> _isOnCurrentDesktop;
    private readonly Action<nint, nint, bool> _attachPair;
    private readonly Action<WindowEvent> _dispatch;
    private readonly List<PendingLaunch> _pending = [];

    public WorkspaceStore Store => _store;

    public WorkspaceRestoreCoordinator(
        WorkspaceStore store, uint ownPid, Func<AppState> getState, Func<IReadOnlyList<string>> getExcluded,
        Func<nint, bool> isOnCurrentDesktop, Action<nint, nint, bool> attachPair, Action<WindowEvent> dispatch)
    {
        _store = store; _ownPid = ownPid; _getState = getState; _getExcluded = getExcluded;
        _isOnCurrentDesktop = isOnCurrentDesktop; _attachPair = attachPair; _dispatch = dispatch;
    }

    public WorkspaceDocument SaveGroupAsWorkspace(string name, TabGroup group)
    {
        List<WorkspaceTabEntry> entries = new(group.Members.Count);
        int activeIndex = 0;
        for (int i = 0; i < group.Members.Count; i++)
        {
            TabMember m = group.Members[i];
            if (m.Identity == group.ActiveWindow) { activeIndex = i; }
            string? exe = WindowEligibilityInspector.TryGetProcessPath(m.Identity.Hwnd);
            string proc = WindowEligibilityInspector.TryGetProcessName(m.Identity.Hwnd) ?? Path.GetFileName(exe ?? "window.exe");
            entries.Add(new WorkspaceTabEntry(proc, exe, m.Title, m.CustomTitle, m.AccentColorHex, m.IsPinned, m.Bounds));
        }

        WorkspaceDefinition def = new(Guid.NewGuid(), name.Trim(), activeIndex, group.DisplayMode == GroupDisplayMode.GroupMaximized, group.SavedRestoreRect, entries);
        return _store.Upsert(def);
    }

    public WorkspaceRestorePlan? BuildRestorePlan(Guid workspaceId)
    {
        WorkspaceDefinition? ws = _store.LoadOrDefault().Document.Workspaces.FirstOrDefault(w => w.Id == workspaceId);
        return ws is null ? null : WorkspaceMatcher.PlanRestore(ws, CollectOpenSnapshots(), _getExcluded(), File.Exists);
    }

    public (bool Ok, string? Error) StartRestore(Guid workspaceId, IReadOnlySet<int>? launchIndices)
    {
        WorkspaceDefinition? ws = _store.LoadOrDefault().Document.Workspaces.FirstOrDefault(w => w.Id == workspaceId);
        if (ws is null) { return (false, "Workspace not found."); }

        WorkspaceRestorePlan plan = WorkspaceMatcher.PlanRestore(ws, CollectOpenSnapshots(), _getExcluded(), File.Exists);
        List<(WorkspaceTabEntry Entry, WindowIdentity Id, bool MakeActive)> matched = CollectLiveMatches(ws, plan);
        RestoreBatchState batch = GroupMatchedWindows(ws, matched);

        for (int i = 0; i < plan.Entries.Count; i++)
        {
            WorkspaceRestoreEntryPlan ep = plan.Entries[i];
            bool shouldLaunch = ep.Status == WorkspaceRestoreEntryStatus.MissingLaunchable
                && (launchIndices is null ? ep.DefaultCheckedToLaunch : launchIndices.Contains(ep.EntryIndex));
            if (shouldLaunch && ep.Entry.ExecutablePath is { } exe)
            {
                TryQueueLaunch(exe, batch, ep.Entry, ep.EntryIndex == ws.ActiveIndex);
            }
        }

        return (true, null);
    }

    public void Tick()
    {
        if (_pending.Count == 0) { return; }
        long now = Environment.TickCount64;
        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            PendingLaunch item = _pending[i];
            if (now >= item.DeadlineMs || TryAttachPendingLaunch(item)) { _pending.RemoveAt(i); }
        }
    }

    private List<OpenWindowSnapshot> CollectOpenSnapshots()
    {
        List<GroupableWindowInfo> raw = WindowDropScanner.EnumerateGroupableWindows(0, _ownPid, _getExcluded(), _isOnCurrentDesktop);
        List<OpenWindowSnapshot> list = new(raw.Count);
        HashSet<WindowIdentity> seen = [];
        for (int i = 0; i < raw.Count; i++)
        {
            GroupableWindowInfo w = raw[i];
            if (seen.Add(w.Identity)) { list.Add(new OpenWindowSnapshot(w.Identity, w.ProcessName, w.ExecutablePath, w.Title, w.Bounds)); }
        }

        foreach (TabGroup group in _getState().Groups)
        {
            foreach (TabMember m in group.Members)
            {
                if (!seen.Add(m.Identity) || WindowInspector.TryGetIdentity(m.Identity.Hwnd) != m.Identity) { continue; }
                list.Add(new OpenWindowSnapshot(m.Identity, WindowEligibilityInspector.TryGetProcessName(m.Identity.Hwnd) ?? string.Empty, WindowEligibilityInspector.TryGetProcessPath(m.Identity.Hwnd), WindowInspector.GetWindowTitle(m.Identity.Hwnd), m.Bounds));
            }
        }

        return list;
    }

    private static List<(WorkspaceTabEntry Entry, WindowIdentity Id, bool MakeActive)> CollectLiveMatches(WorkspaceDefinition ws, WorkspaceRestorePlan plan)
    {
        List<(WorkspaceTabEntry, WindowIdentity, bool)> list = [];
        for (int i = 0; i < plan.Entries.Count; i++)
        {
            WorkspaceRestoreEntryPlan ep = plan.Entries[i];
            if (ep.Status == WorkspaceRestoreEntryStatus.MatchedOpen && ep.MatchedWindow is { } win && WindowInspector.TryGetIdentity(win.Identity.Hwnd) == win.Identity)
            {
                list.Add((ep.Entry, win.Identity, ep.EntryIndex == ws.ActiveIndex));
            }
        }
        return list;
    }

    private RestoreBatchState GroupMatchedWindows(WorkspaceDefinition ws, List<(WorkspaceTabEntry Entry, WindowIdentity Id, bool MakeActive)> matched)
    {
        RestoreBatchState batch = new() { WantsGroupMaximized = ws.IsGroupMaximized, SavedRestoreRect = ws.SavedRestoreRect };
        if (matched.Count == 0) { return batch; }

        batch.AnchorIdentity = matched[0].Id;
        batch.AnchorEntry = matched[0].Entry;
        batch.AnchorMakeActive = matched[0].MakeActive;
        if (matched.Count == 1) { return batch; }

        for (int i = 1; i < matched.Count; i++) { _attachPair(batch.AnchorIdentity.Hwnd, matched[i].Id.Hwnd, matched[i].MakeActive); }
        TabGroup? group = _getState().FindGroupByWindow(batch.AnchorIdentity);
        if (group is null) { return batch; }

        batch.GroupId = group.Id;
        for (int i = 0; i < matched.Count; i++)
        {
            ApplyMetadata(group.Id, matched[i].Id, matched[i].Entry);
            if (matched[i].MakeActive) { _dispatch(new SwitchTabRequested(group.Id, matched[i].Id)); }
        }
        if (batch.WantsGroupMaximized && group.DisplayMode != GroupDisplayMode.GroupMaximized)
        {
            _dispatch(new ToggleGroupMaximizeRequested(group.Id, group.ActiveMember.WorkArea, group.ActiveMember.Dpi));
        }
        batch.AnchorMakeActive = false;
        return batch;
    }

    private void TryQueueLaunch(string exePath, RestoreBatchState batch, WorkspaceTabEntry entry, bool makeActive)
    {
        if (!exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            || !File.Exists(exePath)
            || ProcessExclusionMatcher.IsExcluded(exePath, _getExcluded()))
        {
            return;
        }
        try
        {
            Process? proc = Process.Start(new ProcessStartInfo(exePath) { UseShellExecute = false });
            if (proc is not null)
            {
                long startTicks = 0;
                try { startTicks = proc.StartTime.ToUniversalTime().Ticks; }
                catch (InvalidOperationException) { }
                _pending.Add(new PendingLaunch(proc.Id, startTicks, batch, entry, makeActive, Environment.TickCount64 + LaunchDeadlineMs));
                proc.Dispose();
            }
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) { }
    }

    private bool TryAttachPendingLaunch(PendingLaunch pending)
    {
        Process proc;
        try { proc = Process.GetProcessById(pending.Pid); }
        catch (ArgumentException) { return true; }

        using (proc)
        {
            if (proc.HasExited) { return true; }
            proc.Refresh();
            nint hwnd = proc.MainWindowHandle;
            if (hwnd == 0 || !WindowEligibilityInspector.EvaluateEligibility(hwnd, _ownPid, _getExcluded()).IsEligible) { return false; }
            if (WindowInspector.TryGetIdentity(hwnd) is not { } id) { return false; }
            // Verify full process start time so a reused PID cannot hijack an unrelated window.
            if (pending.StartTicksUtc > 0 && Math.Abs(id.ProcessStartTicksUtc - pending.StartTicksUtc) > TimeSpan.TicksPerMillisecond * 100)
            {
                return true;
            }

            RestoreBatchState batch = pending.Batch;
            if (!batch.AnchorIdentity.IsValid || WindowInspector.TryGetIdentity(batch.AnchorIdentity.Hwnd) != batch.AnchorIdentity)
            {
                batch.AnchorIdentity = id;
                batch.AnchorEntry = pending.Entry;
                batch.AnchorMakeActive = pending.MakeActive;
                return true;
            }

            TabGroup? existing = batch.GroupId != Guid.Empty ? _getState().FindGroupById(batch.GroupId) : null;
            nint anchorHwnd = existing?.ActiveWindow.Hwnd ?? batch.AnchorIdentity.Hwnd;
            if (anchorHwnd == hwnd) { return true; }

            _attachPair(anchorHwnd, hwnd, pending.MakeActive);
            if (_getState().FindGroupByWindow(id) is { } group)
            {
                bool firstGroup = batch.GroupId == Guid.Empty;
                batch.GroupId = group.Id;
                if (batch.AnchorEntry is not null) { ApplyMetadata(group.Id, batch.AnchorIdentity, batch.AnchorEntry); batch.AnchorEntry = null; }
                ApplyMetadata(group.Id, id, pending.Entry);
                if (batch.AnchorMakeActive && !pending.MakeActive) { _dispatch(new SwitchTabRequested(group.Id, batch.AnchorIdentity)); batch.AnchorMakeActive = false; }
                if (firstGroup && batch.WantsGroupMaximized && group.DisplayMode != GroupDisplayMode.GroupMaximized) { _dispatch(new ToggleGroupMaximizeRequested(group.Id, group.ActiveMember.WorkArea, group.ActiveMember.Dpi)); }
            }
            return true;
        }
    }

    private void ApplyMetadata(Guid groupId, WindowIdentity id, WorkspaceTabEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.CustomTitle)) { _dispatch(new SetTabCustomTitleRequested(groupId, id, entry.CustomTitle)); }
        if (!string.IsNullOrWhiteSpace(entry.AccentColorHex)) { _dispatch(new SetTabAccentColorRequested(groupId, id, entry.AccentColorHex)); }
        if (entry.IsPinned) { _dispatch(new SetTabPinnedRequested(groupId, id, true)); }
    }
}
