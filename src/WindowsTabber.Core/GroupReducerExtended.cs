namespace WindowsTabber.Core;

/// <summary>
/// Phase 1 reducer transitions: tab reordering, whole-group minimize/restore, native maximize
/// interception, modal-dialog gating, virtual desktop visibility, hung state, and recovery.
/// </summary>
internal static class GroupReducerExtended
{
    public static AppState HandleReorderTab(AppState state, ReorderTabRequested evt, List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupById(evt.GroupId);
        if (group is null) { return state; }
        int from = FindMemberIndex(group.Members, evt.Window);
        if (from < 0) { return state; }

        int pinnedCount = GroupReducerV1.CountLeadingPinned(group.Members);
        bool isPinned = group.Members[from].IsPinned;
        int minIndex = isPinned ? 0 : pinnedCount;
        int maxIndex = isPinned ? Math.Max(0, pinnedCount - 1) : group.Members.Count - 1;
        int to = Math.Clamp(evt.NewIndex, minIndex, maxIndex);
        if (from == to) { return state; }

        List<TabMember> reordered = [.. group.Members];
        TabMember item = reordered[from];
        reordered.RemoveAt(from);
        reordered.Insert(to, item);

        TabGroup updated = group with { Members = reordered };
        AppState next = GroupReducerActions.ReplaceGroup(state, updated);
        commands.Add(new WriteJournalCommand(next.Groups));
        commands.Add(new UpdateStripTabsCommand(updated.Id, updated.Members, updated.ActiveWindow));
        return next;
    }

    public static AppState HandleGroupMinimized(AppState state, GroupMinimized evt, List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupByWindow(evt.ActiveWindow);
        if (group is null || group.ActiveWindow != evt.ActiveWindow || group.IsMinimizedHidden) { return state; }

        List<TabMember> members = [.. group.Members.Select(m => m.Identity == evt.ActiveWindow ? m with { IsMinimized = true } : m)];
        TabGroup updated = group with { Members = members, IsMinimizedHidden = true };
        AppState next = GroupReducerActions.ReplaceGroup(state, updated);
        commands.Add(new HideStripCommand(group.Id));
        return next;
    }

    public static AppState HandleGroupRestored(AppState state, GroupRestored evt, List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupByWindow(evt.Window);
        if (group is null) { return state; }

        bool wasHidden = group.IsMinimizedHidden;
        bool switchingActive = group.ActiveWindow != evt.Window;
        WindowIdentity previousActive = group.ActiveWindow;
        bool minimizePrev = switchingActive && state.InactiveMode == InactiveWindowMode.AlwaysMinimized;

        List<TabMember> members = BuildRestoredMembers(group.Members, previousActive, evt, minimizePrev);
        TabGroup updated = group with
        {
            Members = members,
            ActiveWindow = evt.Window,
            PendingActiveWindow = null,
            IsMinimizedHidden = false
        };
        AppState next = GroupReducerActions.ReplaceGroup(state, updated);
        StripPlacementResult placement = GroupReducerActions.ComputeStripForGroup(
            updated, evt.Bounds, evt.Dpi, evt.WorkArea, state.StripGapDips, state.StripHeightDips);

        if (switchingActive)
        {
            commands.Add(new WriteJournalCommand(next.Groups));
            commands.Add(new UpdateStripTabsCommand(updated.Id, updated.Members, updated.ActiveWindow));
            GroupReducerActions.EmitInactivePlacement(state.InactiveMode, previousActive, evt.Window, evt.Bounds, commands);
        }

        if (wasHidden && !updated.IsDesktopHidden && updated.DisplayMode != GroupDisplayMode.FullscreenHidden)
        {
            commands.Add(new ShowStripCommand(updated.Id, updated.ActiveWindow));
        }

        commands.Add(new MoveStripCommand(updated.Id, updated.ActiveWindow, placement.StripRect, evt.Dpi));
        return next;
    }

    public static AppState HandleNativeMaximizeObserved(AppState state, NativeMaximizeObserved evt, List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupByWindow(evt.Window);
        if (group is null || group.ActiveWindow != evt.Window || group.DisplayMode == GroupDisplayMode.FullscreenHidden)
        {
            return state;
        }

        StripPlacementResult reserved = StripGeometry.ComputeReservedTop(evt.WorkArea, evt.Dpi, state.StripGapDips, state.StripHeightDips);
        PixelRect maxBounds = reserved.NudgedWindowRect ?? evt.WorkArea;
        List<TabMember> members = [.. group.Members.Select(m => m.Identity == evt.Window ? m with { Bounds = maxBounds, Dpi = evt.Dpi, WorkArea = evt.WorkArea } : m)];
        TabGroup maximized = group with
        {
            Members = members,
            DisplayMode = GroupDisplayMode.GroupMaximized,
            SavedRestoreRect = evt.NormalBounds
        };

        AppState next = GroupReducerActions.ReplaceGroup(state, maximized);
        commands.Add(new WriteJournalCommand(next.Groups));
        commands.Add(new RestoreForGroupMaximizeCommand(evt.Window, maxBounds, evt.NormalBounds));
        commands.Add(new MoveStripCommand(group.Id, evt.Window, reserved.StripRect, evt.Dpi));
        return next;
    }

    public static AppState HandleUngroupGroup(AppState state, Guid groupId, List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupById(groupId);
        return group is null ? state : DissolveSingleGroup(state, group, commands);
    }

    public static AppState HandleUngroupAll(AppState state, List<EffectCommand> commands)
    {
        if (state.Groups.Count == 0) { return state; }
        AppState next = state;
        List<TabGroup> snapshot = [.. state.Groups];
        for (int i = 0; i < snapshot.Count; i++)
        {
            next = DissolveSingleGroup(next, snapshot[i], commands);
        }

        return next;
    }

    public static AppState HandleResponsivenessChanged(AppState state, WindowResponsivenessChanged evt, List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupByWindow(evt.Window);
        if (group is null || group.FindMember(evt.Window) is not { } member || member.IsUnresponsive == evt.IsUnresponsive)
        {
            return state;
        }

        List<TabMember> members = [.. group.Members.Select(m => m.Identity == evt.Window ? m with { IsUnresponsive = evt.IsUnresponsive } : m)];
        TabGroup updated = group with { Members = members };
        commands.Add(new UpdateStripTabsCommand(updated.Id, updated.Members, updated.ActiveWindow));
        return GroupReducerActions.ReplaceGroup(state, updated);
    }

    public static AppState HandleModalStateChanged(AppState state, ModalStateChanged evt)
    {
        TabGroup? group = state.FindGroupByWindow(evt.Window);
        if (group is null || group.ActiveWindow != evt.Window || group.IsModalBlocked == evt.IsBlocked)
        {
            return state;
        }

        return GroupReducerActions.ReplaceGroup(state, group with { IsModalBlocked = evt.IsBlocked });
    }

    public static AppState HandleVirtualDesktopChanged(AppState state, VirtualDesktopVisibilityChanged evt, List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupById(evt.GroupId);
        if (group is null) { return state; }
        bool nextHidden = !evt.IsOnCurrentDesktop;
        if (group.IsDesktopHidden == nextHidden) { return state; }

        TabGroup updated = group with { IsDesktopHidden = nextHidden };
        if (nextHidden)
        {
            commands.Add(new HideStripCommand(group.Id));
        }
        else if (!updated.ShouldHideStrip)
        {
            commands.Add(new ShowStripCommand(group.Id, group.ActiveWindow));
        }

        return GroupReducerActions.ReplaceGroup(state, updated);
    }

    public static AppState HandleStripGapChanged(AppState state, StripGapChanged evt, List<EffectCommand> commands)
    {
        int clamped = Math.Clamp(evt.StripGapDips, 0, StripGeometry.MaxStripGapDips);
        if (state.StripGapDips == clamped) { return state; }

        AppState next = state with { StripGapDips = clamped };
        List<TabGroup> updatedGroups = new(state.Groups.Count);
        for (int i = 0; i < state.Groups.Count; i++)
        {
            TabGroup group = state.Groups[i];
            TabMember active = group.ActiveMember;
            StripPlacementResult placement = GroupReducerActions.ComputeStripForGroup(
                group, active.Bounds, active.Dpi, active.WorkArea, clamped, state.StripHeightDips);
            if (placement.NudgedWindowRect is { } nudged && !group.IsMinimizedHidden)
            {
                List<TabMember> members = [.. group.Members.Select(m => m.Identity == active.Identity ? m with { Bounds = nudged } : m)];
                group = group with { Members = members };
                commands.Add(new MoveWindowCommand(active.Identity, nudged));
            }

            updatedGroups.Add(group);
            if (!group.ShouldHideStrip)
            {
                commands.Add(new MoveStripCommand(group.Id, active.Identity, placement.StripRect, active.Dpi));
            }
        }

        return next with { Groups = updatedGroups };
    }

    public static AppState HandleRecoverGroup(AppState state, RecoverGroupRequested evt, List<EffectCommand> commands)
    {
        if (evt.Members.Count < 2 || state.FindGroupById(evt.GroupId) is not null) { return state; }
        if (evt.Members.Any(m => state.FindGroupByWindow(m.Identity) is not null)) { return state; }

        TabMember active = evt.Members.FirstOrDefault(m => m.Identity == evt.ActiveWindow) ?? evt.Members[0];
        bool minimizeInactive = state.InactiveMode == InactiveWindowMode.AlwaysMinimized;
        List<TabMember> normalized = GroupReducerV1.NormalizePinnedPrefix(
            [.. evt.Members.Select(m => m.Identity == active.Identity ? m with { IsMinimized = false } : m with { IsMinimized = minimizeInactive || m.IsMinimized })]);

        GroupDisplayMode mode = evt.IsGroupMaximized && evt.SavedRestoreRect is not null
            ? GroupDisplayMode.GroupMaximized
            : GroupDisplayMode.Normal;
        TabGroup group = new(evt.GroupId, normalized, active.Identity, mode, mode == GroupDisplayMode.GroupMaximized ? evt.SavedRestoreRect : null);
        StripPlacementResult placement = GroupReducerActions.ComputeStripForGroup(group, active.Bounds, active.Dpi, active.WorkArea, state.StripGapDips, state.StripHeightDips);

        AppState next = state with { Groups = [.. state.Groups, group] };
        commands.Add(new CreateStripCommand(group.Id, active.Identity, placement.StripRect, active.Dpi, normalized, active.Identity));
        return next;
    }

    internal static int FindMemberIndex(IReadOnlyList<TabMember> members, WindowIdentity id)
    {
        for (int i = 0; i < members.Count; i++)
        {
            if (members[i].Identity == id) { return i; }
        }

        return -1;
    }

    private static List<TabMember> BuildRestoredMembers(
        IReadOnlyList<TabMember> members,
        WindowIdentity previousActive,
        GroupRestored evt,
        bool minimizePrev)
    {
        List<TabMember> result = new(members.Count);
        for (int i = 0; i < members.Count; i++)
        {
            TabMember m = members[i];
            if (m.Identity == evt.Window)
            {
                result.Add(m with { Bounds = evt.Bounds, Dpi = evt.Dpi, WorkArea = evt.WorkArea, IsMinimized = false });
            }
            else if (minimizePrev && m.Identity == previousActive)
            {
                result.Add(m with { IsMinimized = true });
            }
            else
            {
                result.Add(m);
            }
        }

        return result;
    }

    private static AppState DissolveSingleGroup(AppState state, TabGroup group, List<EffectCommand> commands)
    {
        AppState next = state with { Groups = [.. state.Groups.Where(g => g.Id != group.Id)] };
        commands.Add(new WriteJournalCommand(next.Groups));
        commands.Add(new DestroyStripCommand(group.Id));

        for (int i = 0; i < group.Members.Count; i++)
        {
            if (group.Members[i].IsMinimized)
            {
                commands.Add(new RestoreWindowCommand(group.Members[i].Identity));
            }
        }

        if (group.SavedRestoreRect is { } saved)
        {
            commands.Add(new MoveWindowCommand(group.ActiveWindow, saved));
        }

        return next;
    }
}
