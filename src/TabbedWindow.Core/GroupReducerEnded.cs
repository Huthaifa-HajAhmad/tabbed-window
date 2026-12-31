namespace TabbedWindow.Core;

/// <summary>Remembers groups that the user ended, and brings one of them back ("Reopen last group").</summary>
internal static class GroupReducerEnded
{
    public static AppState Remember(AppState before, AppState after, WindowEvent evt)
    {
        // A group that ends because its windows closed cannot come back, so only the user's own commands count.
        if (evt is not (UngroupGroupRequested or UngroupAllRequested or DetachTabRequested or UndoAutoGroupRequested)) { return after; }
        List<TabGroup> ended = [.. before.Groups.Where(g => after.FindGroupById(g.Id) is null)];
        return ended.Count == 0 ? after : after with { EndedGroups = [.. after.EndedGroups.Concat(ended).TakeLast(AppState.MaxEndedGroups)] };
    }

    public static AppState HandleReopen(AppState state, ReopenGroupRequested evt, List<EffectCommand> commands)
    {
        TabGroup ended = evt.Ended;
        if (evt.OpenWindows.Count < 2 || evt.OpenWindows.Any(m => state.FindGroupByWindow(m.Identity) is not null)) { return state; }

        TabMember active = evt.OpenWindows.FirstOrDefault(m => m.Identity == ended.ActiveWindow) ?? evt.OpenWindows[0];
        // The old place can be on a monitor that is gone now.
        bool isSameMonitor = active.WorkArea == ended.ActiveMember.WorkArea;
        bool isMaximized = isSameMonitor && ended.SavedRestoreRect is not null;
        TabGroup group = new(
            ended.Id, [], active.Identity,
            isMaximized ? GroupDisplayMode.GroupMaximized : GroupDisplayMode.Normal,
            isMaximized ? ended.SavedRestoreRect : null);
        // A minimized window has no useful place of its own.
        PixelRect oldBounds = isSameMonitor ? ended.ActiveMember.Bounds : active.IsMinimized ? StripGeometry.GetDefaultRestoreRect(active.WorkArea) : active.Bounds;
        StripPlacementResult placement = GroupReducerActions.ComputeStripForGroup(group, oldBounds, active.Dpi, active.WorkArea, state.StripGapDips, state.StripHeightDips);
        PixelRect bounds = placement.NudgedWindowRect ?? oldBounds;

        List<TabMember> members = GroupReducerV1.NormalizePinnedPrefix(KeepOldOrder(ended, evt.OpenWindows, active.Identity, bounds));
        List<EffectCommand> placeOthers = [];
        if (state.InactiveMode == InactiveWindowMode.AlwaysMinimized) { GroupReducerActions.MinimizeInactiveMembers(members, active.Identity, placeOthers); }
        else { GroupReducerActions.RestoreAndStackInactive(members, active.Identity, bounds, placeOthers); }

        AppState next = state with
        {
            Groups = [.. state.Groups, group with { Members = members }],
            EndedGroups = [.. state.EndedGroups.Where(g => g.Id != ended.Id)]
        };
        commands.Add(new WriteJournalCommand(next.Groups));
        // The border width of a minimized window is unknown, so it is restored first and then moved to the exact place.
        commands.Add(active.IsMinimized ? new RestoreInactiveCommand(active.Identity, bounds) : new MoveWindowCommand(active.Identity, bounds));
        commands.Add(new CreateStripCommand(ended.Id, active.Identity, placement.StripRect, active.Dpi, members, active.Identity));
        commands.AddRange(placeOthers);
        commands.Add(new ActivateWindowCommand(active.Identity));
        return next;
    }

    // Title, size and monitor are as they are now. Order, name, color, pin and rule come from the old group.
    private static List<TabMember> KeepOldOrder(TabGroup ended, IReadOnlyList<TabMember> openWindows, WindowIdentity active, PixelRect bounds)
    {
        List<TabMember> members = [];
        foreach (TabMember old in ended.Members)
        {
            if (openWindows.FirstOrDefault(m => m.Identity == old.Identity) is not { } now) { continue; }
            TabMember member = old with { Title = now.Title, Bounds = now.Bounds, Dpi = now.Dpi, WorkArea = now.WorkArea, IsMinimized = now.IsMinimized, IsUnresponsive = false };
            members.Add(now.Identity == active ? member with { Bounds = bounds, IsMinimized = false } : member);
        }

        return members;
    }
}
