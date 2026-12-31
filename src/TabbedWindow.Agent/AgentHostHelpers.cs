using TabbedWindow.Core;
using TabbedWindow.Platform;

namespace TabbedWindow.Agent;

/// <summary>
/// Helpers for demo layout resets and crash-journal group reconstruction,
/// kept separate from <see cref="AgentHost"/> so each file stays concise.
/// </summary>
internal static class AgentHostHelpers
{
    public static TabMember? BuildMember(nint hwnd)
    {
        WindowIdentity? id = WindowInspector.TryGetIdentity(hwnd);
        PixelRect? bounds = WindowInspector.TryGetExtendedFrameBounds(hwnd);
        return id is null || bounds is null ? null : new TabMember(
            id.Value, WindowInspector.GetWindowTitle(hwnd), bounds.Value, WindowInspector.GetWindowDpi(hwnd),
            WindowInspector.GetMonitorWorkArea(hwnd), WindowInspector.IsWindowMinimized(hwnd));
    }

    public static void ApplyDemoBounds(
        WindowController windows,
        PendingCoordinator coordinator,
        AgentCommandExecutor executor,
        AppState state,
        WindowIdentity narrowId,
        WindowIdentity wideId,
        PixelRect narrowBounds,
        PixelRect wideBounds,
        Action<WindowEvent> dispatch)
    {
        windows.MoveWindowAsync(narrowId.Hwnd, narrowBounds);
        if (state.InactiveMode != InactiveWindowMode.AlwaysMinimized)
        {
            coordinator.BeginRestoreBehind(wideId, narrowId, wideBounds);
        }

        dispatch(new WindowBoundsChanged(
            narrowId,
            narrowBounds,
            WindowInspector.GetWindowDpi(narrowId.Hwnd),
            WindowInspector.GetMonitorWorkArea(narrowId.Hwnd)));
        executor.RepairAllZOrders();
    }

    public static void RecoverJournalGroups(
        RecoveryJournal journal,
        Dictionary<nint, WindowIdentity> identities,
        Func<nint, bool> isEligible,
        Func<AppState> getState,
        Action<WindowEvent> dispatch)
    {
        JournalDocument? doc = journal.TryLoad();
        if (doc is null || doc.Groups.Count == 0) { return; }
        IReadOnlyList<JournalGroupEntry> liveGroups = RecoveryJournal.ReconcileLiveGroups(doc, WindowInspector.TryGetIdentity);
        foreach (JournalGroupEntry entry in liveGroups)
        {
            List<TabMember> members = [];
            WindowIdentity activeId = default;
            for (int i = 0; i < entry.Members.Count; i++)
            {
                JournalMemberEntry m = entry.Members[i];
                WindowIdentity id = m.ToIdentity();
                if (!isEligible(id.Hwnd)) { continue; }
                identities[id.Hwnd] = id;
                members.Add(new TabMember(
                    id,
                    WindowInspector.GetWindowTitle(id.Hwnd),
                    m.ToBounds(),
                    WindowInspector.GetWindowDpi(id.Hwnd),
                    WindowInspector.GetMonitorWorkArea(id.Hwnd),
                    WindowInspector.IsWindowMinimized(id.Hwnd),
                    IsUnresponsive: false,
                    m.IsPinned,
                    m.CustomTitle,
                    m.AccentColorHex,
                    m.AutoGroupedRuleId,
                    m.AutoGroupedRuleName));
                if (m.IsActive) { activeId = id; }
            }

            if (members.Count < 2) { continue; }
            if (!activeId.IsValid) { activeId = members[0].Identity; }
            PixelRect? saved = entry.RestoreLeft is { } l && entry.RestoreTop is { } t
                && entry.RestoreRight is { } r && entry.RestoreBottom is { } b
                ? new PixelRect(l, t, r, b)
                : null;
            dispatch(new RecoverGroupRequested(entry.GroupId, members, activeId, entry.IsGroupMaximized, saved));
        }

        journal.Save(getState().Groups);
    }

    public static void RestoreAllWindows(WindowController windows, AppState? state)
    {
        if (state is null) { return; }
        foreach (TabGroup group in state.Groups)
        {
            foreach (TabMember member in group.Members)
            {
                if (member.IsMinimized && WindowInspector.TryGetIdentity(member.Identity.Hwnd) == member.Identity)
                {
                    WindowController.ShowNoActivateAsync(member.Identity.Hwnd);
                }
            }

            if (group.DisplayMode == GroupDisplayMode.GroupMaximized && group.SavedRestoreRect is { } saved
                && WindowInspector.TryGetIdentity(group.ActiveWindow.Hwnd) == group.ActiveWindow)
            {
                windows.MoveWindowAsync(group.ActiveWindow.Hwnd, saved);
            }
        }
    }
}
