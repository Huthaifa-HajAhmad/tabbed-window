namespace TabbedWindow.Core;

/// <summary>
/// Grouping creation and member-addition transitions split from <see cref="GroupReducer"/>
/// to keep each file concise and easy to follow.
/// </summary>
internal static class GroupReducerGrouping
{
    public static AppState HandleGroupWindows(
        AppState state,
        GroupWindowsRequested evt,
        List<EffectCommand> commands)
    {
        if (evt.Target.Identity == evt.Incoming.Identity)
        {
            return state;
        }

        // Ignore drops between two windows that already share a group.
        TabGroup? existingIncomingGroup = state.FindGroupByWindow(evt.Incoming.Identity);
        TabGroup? existingTargetGroup = state.FindGroupByWindow(evt.Target.Identity);
        if (existingIncomingGroup is not null && existingTargetGroup is not null && existingIncomingGroup.Id == existingTargetGroup.Id)
        {
            return state;
        }

        // Remove incoming window from any previous group first so it belongs to at most one group.
        if (existingIncomingGroup is not null)
        {
            TabMember earlier = existingIncomingGroup.FindMember(evt.Incoming.Identity)!;
            evt = evt with { Incoming = evt.Incoming with { CustomTitle = earlier.CustomTitle, AccentColorHex = earlier.AccentColorHex } };
            state = GroupReducer.RemoveFromGroup(state, existingIncomingGroup.Id, evt.Incoming.Identity, false, commands);
            if (state.FindGroupByWindow(evt.Incoming.Identity) is not null) { return state; } // An open dialog keeps it there.
            existingTargetGroup = state.FindGroupByWindow(evt.Target.Identity);
        }

        return existingTargetGroup is not null
            ? AddMemberToExistingGroup(state, existingTargetGroup, evt.Incoming, evt.ActivateIncoming, evt.InsertIndex, commands)
            : CreateNewGroup(state, evt, commands);
    }

    private static AppState CreateNewGroup(
        AppState state,
        GroupWindowsRequested evt,
        List<EffectCommand> commands)
    {
        Guid groupId = Guid.NewGuid();
        StripPlacementResult placement = StripGeometry.ComputeDocked(
            evt.Target.Bounds, evt.Target.WorkArea, evt.Target.Dpi, state.StripGapDips, state.StripHeightDips);
        PixelRect activeBounds = placement.NudgedWindowRect ?? evt.Target.Bounds;
        bool minimizeInactive = state.InactiveMode == InactiveWindowMode.AlwaysMinimized;
        TabMember activeMember = evt.ActivateIncoming
            ? evt.Incoming with { Bounds = activeBounds, Dpi = evt.Target.Dpi, WorkArea = evt.Target.WorkArea, IsMinimized = false }
            : evt.Target with { Bounds = activeBounds, IsMinimized = false };
        TabMember inactiveMember = evt.ActivateIncoming
            ? evt.Target with { Bounds = activeBounds, IsMinimized = minimizeInactive }
            : evt.Incoming with { IsMinimized = minimizeInactive };
        List<TabMember> ordered = GroupReducerV1.NormalizePinnedPrefix(
            evt.ActivateIncoming ? [inactiveMember, activeMember] : [activeMember, inactiveMember]);

        PixelRect? restoreRect = FindRestoreRect(evt);
        TabGroup group = new(groupId, ordered, activeMember.Identity, restoreRect is null ? GroupDisplayMode.Normal : GroupDisplayMode.GroupMaximized, restoreRect);
        AppState next = state with { Groups = [.. state.Groups, group] };

        // Write the recovery journal before issuing any command that moves or minimizes windows.
        commands.Add(new WriteJournalCommand(next.Groups));
        if (evt.ActivateIncoming && evt.Incoming.Bounds != activeBounds) { commands.Add(new MoveWindowCommand(activeMember.Identity, activeBounds)); }
        else if (!evt.ActivateIncoming && placement.NudgedWindowRect is { } nudged) { commands.Add(new MoveWindowCommand(activeMember.Identity, nudged)); }

        commands.Add(new CreateStripCommand(groupId, activeMember.Identity, placement.StripRect, activeMember.Dpi, group.Members, activeMember.Identity));
        GroupReducerActions.EmitInactivePlacement(state.InactiveMode, inactiveMember.Identity, activeMember.Identity, activeBounds, commands);
        return next;
    }

    // A group on a maximized window is maximized too. Null means that the target has a normal size.
    private static PixelRect? FindRestoreRect(GroupWindowsRequested evt)
    {
        PixelRect area = evt.Target.WorkArea;
        if (!StripGeometry.FillsWorkArea(evt.Target.Bounds, area)) { return null; }
        bool hasOwnSize = evt.ActivateIncoming && evt.Incoming.WorkArea == area && !StripGeometry.FillsWorkArea(evt.Incoming.Bounds, area);
        return hasOwnSize ? evt.Incoming.Bounds : StripGeometry.GetDefaultRestoreRect(area);
    }

    private static AppState AddMemberToExistingGroup(
        AppState state,
        TabGroup group,
        TabMember incoming,
        bool activateIncoming,
        int? insertIndex,
        List<EffectCommand> commands)
    {
        bool minimize = state.InactiveMode == InactiveWindowMode.AlwaysMinimized;
        TabMember activeNow = group.ActiveMember;
        if (!activateIncoming)
        {
            TabMember member = incoming with { IsMinimized = minimize };
            List<TabMember> nextMembers = InsertMember(group.Members, member, insertIndex);
            TabGroup updated = group with { Members = nextMembers };
            AppState next = GroupReducerActions.ReplaceGroup(state, updated);
            commands.Add(new WriteJournalCommand(next.Groups));
            commands.Add(new UpdateStripTabsCommand(updated.Id, updated.Members, updated.ActiveWindow));
            GroupReducerActions.EmitInactivePlacement(state.InactiveMode, member.Identity, updated.ActiveWindow, activeNow.Bounds, commands);
            return next;
        }

        TabMember promoted = incoming with { Bounds = activeNow.Bounds, Dpi = activeNow.Dpi, WorkArea = activeNow.WorkArea, IsMinimized = false };
        List<TabMember> baseMembers = [.. group.Members.Select(m => m.Identity == activeNow.Identity ? m with { IsMinimized = minimize } : m)];
        List<TabMember> updatedMembers = InsertMember(baseMembers, promoted, insertIndex);
        TabGroup promotedGroup = group with { Members = updatedMembers, ActiveWindow = promoted.Identity, PendingActiveWindow = null };
        AppState promotedState = GroupReducerActions.ReplaceGroup(state, promotedGroup);
        StripPlacementResult placement = GroupReducerActions.ComputeStripForGroup(promotedGroup, activeNow.Bounds, activeNow.Dpi, activeNow.WorkArea, state.StripGapDips, state.StripHeightDips);

        commands.Add(new WriteJournalCommand(promotedState.Groups));
        if (incoming.Bounds != activeNow.Bounds) { commands.Add(new MoveWindowCommand(promoted.Identity, activeNow.Bounds)); }
        commands.Add(new UpdateStripTabsCommand(promotedGroup.Id, promotedGroup.Members, promotedGroup.ActiveWindow));
        commands.Add(new MoveStripCommand(promotedGroup.Id, promotedGroup.ActiveWindow, placement.StripRect, activeNow.Dpi));
        GroupReducerActions.EmitInactivePlacement(state.InactiveMode, activeNow.Identity, promoted.Identity, activeNow.Bounds, commands);
        return promotedState;
    }

    internal static List<TabMember> InsertMember(IReadOnlyList<TabMember> existing, TabMember member, int? insertIndex)
    {
        List<TabMember> list = [.. existing];
        int pinnedCount = GroupReducerV1.CountLeadingPinned(list);
        int minSlot = member.IsPinned ? 0 : pinnedCount;
        int maxSlot = member.IsPinned ? pinnedCount : list.Count;
        if (insertIndex is { } raw)
        {
            list.Insert(Math.Clamp(raw, minSlot, maxSlot), member);
        }
        else
        {
            list.Insert(maxSlot, member);
        }

        return list;
    }
}
