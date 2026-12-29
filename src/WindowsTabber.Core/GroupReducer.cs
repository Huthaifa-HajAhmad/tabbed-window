namespace WindowsTabber.Core;

/// <summary>
/// Pure state machine managing tab groups, active tabs, and placement commands.
/// Contains zero Win32 or OS calls so every transition can be unit-tested deterministically.
/// </summary>
public static class GroupReducer
{
    public static ReduceResult Reduce(AppState state, WindowEvent evt)
    {
        List<EffectCommand> commands = [];
        AppState next = evt switch
        {
            GroupWindowsRequested e => HandleGroupWindows(state, e, commands),
            SwitchTabRequested e => HandleSwitchRequested(state, e, commands),
            WindowActivated e => HandleWindowActivated(state, e, commands),
            TabActivationFailed e => HandleActivationFailed(state, e),
            DragStarted e => GroupReducerActions.HandleDragStarted(state, e, commands),
            DragEnded e => GroupReducerActions.HandleDragEnded(state, e, commands),
            WindowBoundsChanged e => GroupReducerActions.HandleBoundsChanged(state, e, commands),
            DetachTabRequested e => RemoveFromGroup(state, e.GroupId, e.Window, isDestroyed: false, commands),
            WindowDestroyed e => HandleWindowDestroyed(state, e, commands),
            ToggleGroupMaximizeRequested e => GroupReducerActions.HandleToggleMaximize(state, e, commands),
            FullscreenChanged e => GroupReducerActions.HandleFullscreenChanged(state, e, commands),
            TitleChanged e => GroupReducerActions.HandleTitleChanged(state, e, commands),
            InactiveModeChanged e => GroupReducerActions.HandleInactiveModeChanged(state, e, commands),
            _ => state
        };

        return new ReduceResult(next, commands);
    }

    private static AppState HandleGroupWindows(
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
            state = RemoveFromGroup(state, existingIncomingGroup.Id, evt.Incoming.Identity, false, commands);
            existingTargetGroup = state.FindGroupByWindow(evt.Target.Identity);
        }

        if (existingTargetGroup is not null)
        {
            return AddMemberToExistingGroup(state, existingTargetGroup, evt.Incoming, commands);
        }

        return CreateNewGroup(state, evt, commands);
    }

    private static AppState CreateNewGroup(
        AppState state,
        GroupWindowsRequested evt,
        List<EffectCommand> commands)
    {
        Guid groupId = Guid.NewGuid();
        StripPlacementResult placement = StripGeometry.ComputeDocked(
            evt.Target.Bounds,
            evt.Target.WorkArea,
            evt.Target.Dpi);
        PixelRect activeBounds = placement.NudgedWindowRect ?? evt.Target.Bounds;
        TabMember activeMember = evt.Target with { Bounds = activeBounds, IsMinimized = false };
        bool minimizeIncoming = state.InactiveMode == InactiveWindowMode.AlwaysMinimized;
        TabMember incomingMember = evt.Incoming with { IsMinimized = minimizeIncoming };

        TabGroup group = new(groupId, [activeMember, incomingMember], activeMember.Identity, GroupDisplayMode.Normal);
        AppState next = state with { Groups = [.. state.Groups, group] };

        // Write the recovery journal before issuing any command that moves or minimizes windows.
        commands.Add(new WriteJournalCommand(next.Groups));
        if (placement.NudgedWindowRect is { } nudged)
        {
            commands.Add(new MoveWindowCommand(activeMember.Identity, nudged));
        }

        commands.Add(new CreateStripCommand(groupId, activeMember.Identity, placement.StripRect, activeMember.Dpi, group.Members, activeMember.Identity));
        GroupReducerActions.EmitInactivePlacement(state.InactiveMode, incomingMember.Identity, activeMember.Identity, activeBounds, commands);
        return next;
    }

    private static AppState AddMemberToExistingGroup(
        AppState state,
        TabGroup group,
        TabMember incoming,
        List<EffectCommand> commands)
    {
        bool minimize = state.InactiveMode == InactiveWindowMode.AlwaysMinimized;
        TabMember member = incoming with { IsMinimized = minimize };
        TabGroup updated = group with { Members = [.. group.Members, member] };
        AppState next = GroupReducerActions.ReplaceGroup(state, updated);

        commands.Add(new WriteJournalCommand(next.Groups));
        commands.Add(new UpdateStripTabsCommand(updated.Id, updated.Members, updated.ActiveWindow));
        GroupReducerActions.EmitInactivePlacement(state.InactiveMode, member.Identity, updated.ActiveWindow, updated.ActiveMember.Bounds, commands);
        return next;
    }

    private static AppState HandleSwitchRequested(
        AppState state,
        SwitchTabRequested evt,
        List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupById(evt.GroupId);
        if (group is null || group.FindMember(evt.Target) is not { } target)
        {
            return state;
        }

        if (group.ActiveWindow == evt.Target)
        {
            // Clicking the already-active tab still brings its window and strip forward.
            commands.Add(new ActivateWindowCommand(evt.Target));
            commands.Add(new RaiseStripCommand(group.Id, evt.Target));
            return state;
        }

        TabMember active = group.ActiveMember;
        // For minimized targets, PendingCoordinator.BeginSwitch owns the full restore -> align -> activate flow.
        if (!target.IsMinimized && target.Bounds != active.Bounds)
        {
            commands.Add(new MoveWindowCommand(target.Identity, active.Bounds));
        }

        commands.Add(new ActivateWindowCommand(target.Identity));
        return GroupReducerActions.ReplaceGroup(state, group with { PendingActiveWindow = target.Identity });
    }

    private static AppState HandleWindowActivated(
        AppState state,
        WindowActivated evt,
        List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupByWindow(evt.Window);
        if (group is null)
        {
            return state;
        }

        if (group.ActiveWindow == evt.Window)
        {
            commands.Add(new RaiseStripCommand(group.Id, evt.Window));
            // Keep PendingActiveWindow intact if a switch to a different tab is still in flight.
            return state;
        }

        WindowIdentity previousActive = group.ActiveWindow;
        TabMember activeRectSource = group.ActiveMember;
        bool minimizePrev = state.InactiveMode == InactiveWindowMode.AlwaysMinimized;

        List<TabMember> updatedMembers = GroupReducerActions.UpdateMemberActivation(
            group.Members, previousActive, evt.Window, activeRectSource.Bounds, minimizePrev);
        TabGroup updated = group with
        {
            Members = updatedMembers,
            ActiveWindow = evt.Window,
            PendingActiveWindow = null
        };
        AppState next = GroupReducerActions.ReplaceGroup(state, updated);

        StripPlacementResult placement = GroupReducerActions.ComputeStripForGroup(
            updated, activeRectSource.Bounds, activeRectSource.Dpi, activeRectSource.WorkArea);
        commands.Add(new WriteJournalCommand(next.Groups));
        commands.Add(new UpdateStripTabsCommand(updated.Id, updated.Members, updated.ActiveWindow));
        commands.Add(new MoveStripCommand(updated.Id, updated.ActiveWindow, placement.StripRect, activeRectSource.Dpi));
        GroupReducerActions.EmitInactivePlacement(state.InactiveMode, previousActive, evt.Window, activeRectSource.Bounds, commands);
        return next;
    }

    private static AppState HandleActivationFailed(AppState state, TabActivationFailed evt)
    {
        TabGroup? group = state.FindGroupById(evt.GroupId);
        if (group is null || group.PendingActiveWindow != evt.Target)
        {
            return state;
        }

        return GroupReducerActions.ReplaceGroup(state, group with { PendingActiveWindow = null });
    }

    private static AppState HandleWindowDestroyed(AppState state, WindowDestroyed evt, List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupByWindow(evt.Window);
        return group is null
            ? state
            : RemoveFromGroup(state, group.Id, evt.Window, isDestroyed: true, commands);
    }

    private static AppState RemoveFromGroup(
        AppState state,
        Guid groupId,
        WindowIdentity target,
        bool isDestroyed,
        List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupById(groupId);
        if (group is null || group.FindMember(target) is not { } removed)
        {
            return state;
        }

        if (!isDestroyed && removed.IsMinimized)
        {
            commands.Add(new RestoreWindowCommand(removed.Identity));
        }

        List<TabMember> remaining = [.. group.Members.Where(m => m.Identity != target)];
        if (remaining.Count < 2)
        {
            return DissolveGroup(state, group, remaining, commands);
        }

        bool promotingNewActive = group.ActiveWindow == target;
        WindowIdentity nextActive = promotingNewActive ? remaining[0].Identity : group.ActiveWindow;
        bool promotedWasMinimized = promotingNewActive && remaining[0].IsMinimized;
        if (promotedWasMinimized)
        {
            remaining[0] = remaining[0] with { IsMinimized = false };
        }

        TabGroup updated = group with
        {
            Members = remaining,
            ActiveWindow = nextActive,
            PendingActiveWindow = group.PendingActiveWindow == target ? null : group.PendingActiveWindow
        };
        AppState next = GroupReducerActions.ReplaceGroup(state, updated);
        commands.Add(new WriteJournalCommand(next.Groups));
        EmitPromotedActiveCommands(updated, promotingNewActive, promotedWasMinimized, commands);
        commands.Add(new UpdateStripTabsCommand(updated.Id, updated.Members, updated.ActiveWindow));
        return next;
    }

    private static void EmitPromotedActiveCommands(
        TabGroup updated,
        bool promotingNewActive,
        bool promotedWasMinimized,
        List<EffectCommand> commands)
    {
        if (promotedWasMinimized)
        {
            commands.Add(new RestoreWindowCommand(updated.ActiveWindow));
        }

        if (!promotingNewActive) { return; }
        TabMember promoted = updated.ActiveMember;
        StripPlacementResult placement = GroupReducerActions.ComputeStripForGroup(updated, promoted.Bounds, promoted.Dpi, promoted.WorkArea);
        commands.Add(new MoveStripCommand(updated.Id, updated.ActiveWindow, placement.StripRect, promoted.Dpi));
        commands.Add(new ActivateWindowCommand(updated.ActiveWindow));
    }

    private static AppState DissolveGroup(
        AppState state,
        TabGroup group,
        List<TabMember> remaining,
        List<EffectCommand> commands)
    {
        AppState next = state with { Groups = [.. state.Groups.Where(g => g.Id != group.Id)] };
        commands.Add(new WriteJournalCommand(next.Groups));
        commands.Add(new DestroyStripCommand(group.Id));

        for (int i = 0; i < remaining.Count; i++)
        {
            if (remaining[i].IsMinimized)
            {
                commands.Add(new RestoreWindowCommand(remaining[i].Identity));
            }
        }

        if (group.SavedRestoreRect is { } saved && remaining.Count == 1)
        {
            commands.Add(new MoveWindowCommand(remaining[0].Identity, saved));
        }

        return next;
    }
}
