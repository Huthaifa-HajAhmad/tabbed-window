namespace TabbedWindow.Core;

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
            GroupWindowsRequested e => GroupReducerGrouping.HandleGroupWindows(state, e, commands),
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
            ReorderTabRequested e => GroupReducerExtended.HandleReorderTab(state, e, commands),
            GroupMinimized e => GroupReducerExtended.HandleGroupMinimized(state, e, commands),
            GroupRestored e => GroupReducerExtended.HandleGroupRestored(state, e, commands),
            NativeMaximizeObserved e => GroupReducerExtended.HandleNativeMaximizeObserved(state, e, commands),
            UngroupGroupRequested e => GroupReducerExtended.HandleUngroupGroup(state, e.GroupId, commands),
            UngroupAllRequested => GroupReducerExtended.HandleUngroupAll(state, commands),
            WindowResponsivenessChanged e => GroupReducerExtended.HandleResponsivenessChanged(state, e, commands),
            ModalStateChanged e => GroupReducerExtended.HandleModalStateChanged(state, e),
            VirtualDesktopVisibilityChanged e => GroupReducerExtended.HandleVirtualDesktopChanged(state, e, commands),
            StripGapChanged e => GroupReducerExtended.HandleStripGapChanged(state, e, commands),
            StripHeightChanged e => GroupReducerV1.HandleStripHeightChanged(state, e, commands),
            SetTabPinnedRequested e => GroupReducerV1.HandleSetTabPinned(state, e, commands),
            SetTabCustomTitleRequested e => GroupReducerV1.HandleSetCustomTitle(state, e, commands),
            SetTabAccentColorRequested e => GroupReducerV1.HandleSetAccentColor(state, e, commands),
            AutoGroupWindowRequested e => GroupReducerV1.HandleAutoGroupWindow(state, e, commands),
            UndoAutoGroupRequested e => RemoveFromGroup(state, e.GroupId, e.Window, isDestroyed: false, commands),
            RecoverGroupRequested e => GroupReducerExtended.HandleRecoverGroup(state, e, commands),
            ReopenGroupRequested e => GroupReducerEnded.HandleReopen(state, e, commands),
            MoveTabToGroupRequested e => GroupReducerMoveTab.Handle(state, e, commands),
            _ => state
        };

        TellStripsAboutMaximize(state, next, commands);
        return new ReduceResult(GroupReducerEnded.Remember(state, RememberUsedGroup(next, evt), evt), commands);
    }

    // The menu of a strip offers "Maximize" or "Restore size", so the strip must know about every change of the mode.
    private static void TellStripsAboutMaximize(AppState before, AppState after, List<EffectCommand> commands)
    {
        if (ReferenceEquals(before.Groups, after.Groups)) { return; }
        foreach (TabGroup group in after.Groups)
        {
            if (before.FindGroupById(group.Id) is not { } earlier || earlier.IsMaximized == group.IsMaximized) { continue; }
            if (commands.Any(c => c is UpdateStripTabsCommand u && u.GroupId == group.Id)) { continue; }
            commands.Add(new UpdateStripTabsCommand(group.Id, group.Members, group.ActiveWindow));
        }
    }

    private static AppState RememberUsedGroup(AppState state, WindowEvent evt)
    {
        WindowIdentity? used = evt switch
        {
            GroupWindowsRequested e => e.Target.Identity,
            ReopenGroupRequested e => e.OpenWindows.Count > 0 ? e.OpenWindows[0].Identity : null,
            SwitchTabRequested e => e.Target,
            MoveTabToGroupRequested e => e.Window,
            WindowActivated e => e.Window,
            _ => null
        };
        return used is { } window && state.FindGroupByWindow(window) is { } group && group.Id != state.LastUsedGroupId
            ? state with { LastUsedGroupId = group.Id }
            : state;
    }

    internal static AppState HandleSwitchRequested(
        AppState state,
        SwitchTabRequested evt,
        List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupById(evt.GroupId);
        if (group is null || group.FindMember(evt.Target) is not { } target) { return state; }
        if (group.ActiveWindow == evt.Target)
        {
            commands.Add(new ActivateWindowCommand(evt.Target));
            commands.Add(new RaiseStripCommand(group.Id, evt.Target));
            return state;
        }

        if (group.IsModalBlocked)
        {
            commands.Add(new ModalBlockedFeedbackCommand(group.Id, group.ActiveWindow));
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
        if (group is null) { return state; }
        if (group.ActiveWindow == evt.Window)
        {
            if (group.IsMinimizedHidden)
            {
                return GroupReducerExtended.HandleGroupRestored(state, new GroupRestored(evt.Window, group.ActiveMember.Bounds, group.ActiveMember.Dpi, group.ActiveMember.WorkArea), commands);
            }
            commands.Add(new RaiseStripCommand(group.Id, evt.Window));
            return state;
        }

        WindowIdentity previousActive = group.ActiveWindow;
        TabMember activeRectSource = group.ActiveMember;
        TabMember activatedMember = group.FindMember(evt.Window)!;
        bool wasMinHidden = group.IsMinimizedHidden;
        bool minimizePrev = state.InactiveMode == InactiveWindowMode.AlwaysMinimized;
        List<TabMember> updatedMembers = GroupReducerActions.UpdateMemberActivation(
            group.Members, previousActive, evt.Window, activeRectSource.Bounds, minimizePrev);
        TabGroup updated = group with { Members = updatedMembers, ActiveWindow = evt.Window, PendingActiveWindow = null, IsMinimizedHidden = false };
        AppState next = GroupReducerActions.ReplaceGroup(state, updated);
        StripPlacementResult placement = GroupReducerActions.ComputeStripForGroup(
            updated, activeRectSource.Bounds, activeRectSource.Dpi, activeRectSource.WorkArea, state.StripGapDips, state.StripHeightDips);

        commands.Add(new WriteJournalCommand(next.Groups));
        if (!wasMinHidden && activatedMember.Bounds != activeRectSource.Bounds) { commands.Add(new MoveWindowCommand(evt.Window, activeRectSource.Bounds)); }
        commands.Add(new UpdateStripTabsCommand(updated.Id, updated.Members, updated.ActiveWindow));
        if (wasMinHidden && !updated.IsDesktopHidden && updated.DisplayMode != GroupDisplayMode.FullscreenHidden) { commands.Add(new ShowStripCommand(updated.Id, updated.ActiveWindow)); }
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

    internal static AppState RemoveFromGroup(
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

        if (!isDestroyed && group.IsModalBlocked) { commands.Add(new ModalBlockedFeedbackCommand(group.Id, group.ActiveWindow)); return state; }
        if (!isDestroyed && removed.IsMinimized) { commands.Add(new RestoreWindowCommand(removed.Identity)); }

        int removedIndex = GroupReducerExtended.FindMemberIndex(group.Members, target);
        PixelRect sharedBounds = group.ActiveMember.Bounds;
        List<TabMember> remaining = [.. group.Members.Where(m => m.Identity != target)];
        if (remaining.Count < 2) { return DissolveGroup(state, group, remaining, commands); }

        bool promotingNewActive = group.ActiveWindow == target;
        // The user can already have chosen the next tab, which is then still on its way to the front.
        int chosenIndex = group.PendingActiveWindow is { } pending ? GroupReducerExtended.FindMemberIndex(remaining, pending) : -1;
        int promoteIndex = chosenIndex >= 0 ? chosenIndex : Math.Min(removedIndex, remaining.Count - 1);
        bool promotedWasMinimized = promotingNewActive && remaining[promoteIndex].IsMinimized;
        WindowIdentity nextActive = promotingNewActive ? remaining[promoteIndex].Identity : group.ActiveWindow;
        if (promotingNewActive) { remaining[promoteIndex] = remaining[promoteIndex] with { IsMinimized = false, Bounds = sharedBounds }; }

        // Here the start of the drag minimized the other tabs, and the group does not see its end.
        if (promotingNewActive && group.IsDragging && state.InactiveMode == InactiveWindowMode.StackedMinimizeOnDrag)
        {
            GroupReducerActions.RestoreAndStackInactive(remaining, nextActive, sharedBounds, commands);
        }

        TabGroup updated = BuildUpdatedAfterRemoval(group, remaining, nextActive, target, promotingNewActive);
        AppState next = GroupReducerActions.ReplaceGroup(state, updated);
        commands.Add(new WriteJournalCommand(next.Groups));
        EmitPromotedActiveCommands(updated, state.StripGapDips, state.StripHeightDips, promotingNewActive, promotedWasMinimized, sharedBounds, commands);
        commands.Add(new UpdateStripTabsCommand(updated.Id, updated.Members, updated.ActiveWindow));
        return next;
    }

    private static TabGroup BuildUpdatedAfterRemoval(TabGroup group, List<TabMember> remaining, WindowIdentity nextActive, WindowIdentity removed, bool promotingNewActive) =>
        group with
        {
            Members = remaining,
            ActiveWindow = nextActive,
            PendingActiveWindow = promotingNewActive || group.PendingActiveWindow == removed ? null : group.PendingActiveWindow,
            IsModalBlocked = promotingNewActive ? false : group.IsModalBlocked,
            // The user drags the active window. When it leaves the group, the drag no longer belongs to the group.
            IsDragging = !promotingNewActive && group.IsDragging
        };

    private static void EmitPromotedActiveCommands(
        TabGroup updated,
        int stripGapDips,
        int stripHeightDips,
        bool promotingNewActive,
        bool promotedWasMinimized,
        PixelRect sharedBounds,
        List<EffectCommand> commands)
    {
        if (promotedWasMinimized) { commands.Add(new RestoreWindowCommand(updated.ActiveWindow)); }
        if (!promotingNewActive) { return; }
        TabMember promoted = updated.ActiveMember;
        commands.Add(new MoveWindowCommand(updated.ActiveWindow, sharedBounds));
        StripPlacementResult placement = GroupReducerActions.ComputeStripForGroup(updated, sharedBounds, promoted.Dpi, promoted.WorkArea, stripGapDips, stripHeightDips);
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

        // The user had already chosen this tab, but the group ended before it came to the front.
        if (group.PendingActiveWindow is { } chosen && remaining.Any(m => m.Identity == chosen)) { commands.Add(new ActivateWindowCommand(chosen)); }

        return next;
    }
}
