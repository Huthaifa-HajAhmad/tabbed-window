namespace TabbedWindow.Core;

/// <summary>
/// Secondary transitions for drag, bounds updates, maximize, fullscreen, titles,
/// and shared state helpers used by <see cref="GroupReducer"/>.
/// </summary>
internal static class GroupReducerActions
{
    public static AppState HandleDragStarted(AppState state, DragStarted evt, List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupByWindow(evt.Window);
        if (group is null || group.ActiveWindow != evt.Window || group.IsDragging) { return state; }
        if (state.InactiveMode != InactiveWindowMode.StackedMinimizeOnDrag) { return ReplaceGroup(state, group with { IsDragging = true }); }

        List<TabMember> members = [.. group.Members];
        MinimizeInactiveMembers(members, group.ActiveWindow, commands);
        return ReplaceGroup(state, group with { Members = members, IsDragging = true });
    }

    public static AppState HandleDragEnded(AppState state, DragEnded evt, List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupByWindow(evt.Window);
        if (group is null || group.ActiveWindow != evt.Window)
        {
            return state;
        }

        GroupDisplayMode nextMode = group.DisplayMode == GroupDisplayMode.GroupMaximized && evt.Bounds != group.ActiveMember.Bounds
            ? GroupDisplayMode.Normal
            : group.DisplayMode;
        PixelRect? nextRestore = nextMode == GroupDisplayMode.Normal ? null : group.SavedRestoreRect;
        TabGroup resizedGroup = group with { DisplayMode = nextMode, SavedRestoreRect = nextRestore };

        StripPlacementResult placement = ComputeStripForGroup(resizedGroup, evt.Bounds, evt.Dpi, evt.WorkArea, state.StripGapDips, state.StripHeightDips);
        PixelRect finalActiveBounds = placement.NudgedWindowRect ?? evt.Bounds;
        List<TabMember> members = ReplaceMemberBounds(group.Members, evt.Window, finalActiveBounds, evt.Dpi, evt.WorkArea);
        List<EffectCommand> inactiveCommands = [];
        if (state.InactiveMode is InactiveWindowMode.Stacked or InactiveWindowMode.StackedMinimizeOnDrag)
        {
            RestoreAndStackInactive(members, evt.Window, finalActiveBounds, inactiveCommands);
        }

        AppState next = ReplaceGroup(state, resizedGroup with { Members = members, IsDragging = false });
        commands.Add(new WriteJournalCommand(next.Groups));

        if (placement.NudgedWindowRect is { } nudged)
        {
            commands.Add(new MoveWindowCommand(evt.Window, nudged));
        }

        commands.Add(new MoveStripCommand(group.Id, evt.Window, placement.StripRect, evt.Dpi));
        commands.AddRange(inactiveCommands);
        return next;
    }

    public static AppState HandleBoundsChanged(AppState state, WindowBoundsChanged evt, List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupByWindow(evt.Window);
        if (group is null || group.ActiveWindow != evt.Window) { return state; }
        TabMember active = group.ActiveMember;
        if (active.Bounds == evt.Bounds && active.Dpi == evt.Dpi && active.WorkArea == evt.WorkArea) { return state; }

        bool preserveMaximized = group.DisplayMode == GroupDisplayMode.GroupMaximized
            && active.Dpi == evt.Dpi
            && active.WorkArea == evt.WorkArea
            && IsWithinTolerance(active.Bounds, evt.Bounds, 4);
        GroupDisplayMode nextMode = group.DisplayMode == GroupDisplayMode.GroupMaximized && !preserveMaximized
            ? GroupDisplayMode.Normal
            : group.DisplayMode;
        PixelRect? nextRestore = nextMode == GroupDisplayMode.Normal ? null : group.SavedRestoreRect;
        TabGroup resizedGroup = group with { DisplayMode = nextMode, SavedRestoreRect = nextRestore };

        StripPlacementResult placement = ComputeStripForGroup(resizedGroup, evt.Bounds, evt.Dpi, evt.WorkArea, state.StripGapDips, state.StripHeightDips);
        PixelRect finalBounds = placement.NudgedWindowRect ?? evt.Bounds;
        List<TabMember> members = ReplaceMemberBounds(group.Members, evt.Window, finalBounds, evt.Dpi, evt.WorkArea);

        if (placement.NudgedWindowRect is { } nudged)
        {
            commands.Add(new MoveWindowCommand(evt.Window, nudged));
        }

        commands.Add(new MoveStripCommand(group.Id, evt.Window, placement.StripRect, evt.Dpi));
        return ReplaceGroup(state, resizedGroup with { Members = members });
    }

    public static AppState HandleToggleMaximize(
        AppState state,
        ToggleGroupMaximizeRequested evt,
        List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupById(evt.GroupId);
        if (group is null || group.DisplayMode == GroupDisplayMode.FullscreenHidden) { return state; }
        TabMember active = group.ActiveMember;
        if (group.DisplayMode == GroupDisplayMode.GroupMaximized && group.SavedRestoreRect is { } restoreRect)
        {
            StripPlacementResult docked = StripGeometry.ComputeDocked(restoreRect, evt.WorkArea, evt.Dpi, state.StripGapDips, state.StripHeightDips);
            PixelRect restoredBounds = docked.NudgedWindowRect ?? restoreRect;
            List<TabMember> restoredMembers = ReplaceMemberBounds(group.Members, active.Identity, restoredBounds, evt.Dpi, evt.WorkArea);
            TabGroup restored = group with { Members = restoredMembers, DisplayMode = GroupDisplayMode.Normal, SavedRestoreRect = null };
            AppState nextRestored = ReplaceGroup(state, restored);
            commands.Add(new WriteJournalCommand(nextRestored.Groups));
            commands.Add(new MoveWindowCommand(active.Identity, restoredBounds));
            commands.Add(new MoveStripCommand(group.Id, active.Identity, docked.StripRect, evt.Dpi));
            return nextRestored;
        }

        StripPlacementResult reserved = StripGeometry.ComputeReservedTop(evt.WorkArea, evt.Dpi, state.StripGapDips, state.StripHeightDips);
        PixelRect maxBounds = reserved.NudgedWindowRect ?? evt.WorkArea;
        List<TabMember> maxMembers = ReplaceMemberBounds(group.Members, active.Identity, maxBounds, evt.Dpi, evt.WorkArea);
        TabGroup maximized = group with { Members = maxMembers, DisplayMode = GroupDisplayMode.GroupMaximized, SavedRestoreRect = active.Bounds };
        AppState nextMax = ReplaceGroup(state, maximized);
        commands.Add(new WriteJournalCommand(nextMax.Groups));
        commands.Add(new MoveWindowCommand(active.Identity, maxBounds));
        commands.Add(new MoveStripCommand(group.Id, active.Identity, reserved.StripRect, evt.Dpi));
        return nextMax;
    }

    public static AppState HandleFullscreenChanged(AppState state, FullscreenChanged evt, List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupByWindow(evt.Window);
        if (group is null || group.ActiveWindow != evt.Window)
        {
            return state;
        }

        if (evt.IsFullscreen && group.DisplayMode != GroupDisplayMode.FullscreenHidden)
        {
            commands.Add(new HideStripCommand(group.Id));
            return ReplaceGroup(state, group with { DisplayMode = GroupDisplayMode.FullscreenHidden });
        }

        if (!evt.IsFullscreen && group.DisplayMode == GroupDisplayMode.FullscreenHidden)
        {
            GroupDisplayMode nextMode = group.SavedRestoreRect is null ? GroupDisplayMode.Normal : GroupDisplayMode.GroupMaximized;
            if (!group.IsMinimizedHidden && !group.IsDesktopHidden) { commands.Add(new ShowStripCommand(group.Id, group.ActiveWindow)); }
            return ReplaceGroup(state, group with { DisplayMode = nextMode });
        }

        return state;
    }

    public static AppState HandleTitleChanged(AppState state, TitleChanged evt, List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupByWindow(evt.Window);
        if (group is null || group.FindMember(evt.Window) is not { } member || member.Title == evt.Title)
        {
            return state;
        }

        List<TabMember> updatedMembers = [.. group.Members.Select(m => m.Identity == evt.Window ? m with { Title = evt.Title } : m)];
        TabGroup updated = group with { Members = updatedMembers };
        commands.Add(new UpdateStripTabsCommand(updated.Id, updated.Members, updated.ActiveWindow));
        return ReplaceGroup(state, updated);
    }

    public static AppState HandleInactiveModeChanged(AppState state, InactiveModeChanged evt, List<EffectCommand> commands)
    {
        if (state.InactiveMode == evt.NewMode)
        {
            return state;
        }

        List<TabGroup> updatedGroups = new(state.Groups.Count);
        List<EffectCommand> windowCommands = [];
        for (int g = 0; g < state.Groups.Count; g++)
        {
            TabGroup group = state.Groups[g];
            List<TabMember> members = [.. group.Members];
            PixelRect activeBounds = group.ActiveMember.Bounds;

            if (evt.NewMode == InactiveWindowMode.AlwaysMinimized)
            {
                MinimizeInactiveMembers(members, group.ActiveWindow, windowCommands);
            }
            else
            {
                RestoreAndStackInactive(members, group.ActiveWindow, activeBounds, windowCommands);
            }

            updatedGroups.Add(group with { Members = members });
        }

        AppState next = state with { InactiveMode = evt.NewMode, Groups = updatedGroups };
        commands.Add(new WriteJournalCommand(next.Groups));
        commands.AddRange(windowCommands);
        return next;
    }

    public static void MinimizeInactiveMembers(List<TabMember> members, WindowIdentity active, List<EffectCommand> commands)
    {
        for (int i = 0; i < members.Count; i++)
        {
            if (members[i].Identity != active && !members[i].IsMinimized)
            {
                members[i] = members[i] with { IsMinimized = true };
                commands.Add(new MinimizeWindowCommand(members[i].Identity));
            }
        }
    }

    public static void EmitInactivePlacement(
        InactiveWindowMode mode,
        WindowIdentity inactive,
        WindowIdentity active,
        PixelRect bounds,
        List<EffectCommand> commands)
    {
        if (mode == InactiveWindowMode.AlwaysMinimized)
        {
            commands.Add(new MinimizeWindowCommand(inactive));
            return;
        }

        commands.Add(new StackBehindCommand(inactive, active, bounds));
    }

    public static StripPlacementResult ComputeStripForGroup(
        TabGroup group,
        PixelRect bounds,
        uint dpi,
        PixelRect workArea,
        int stripGapDips = 0,
        int stripHeightDips = StripGeometry.StripHeightDips) =>
        group.DisplayMode == GroupDisplayMode.GroupMaximized
            ? StripGeometry.ComputeReservedTop(workArea, dpi, stripGapDips, stripHeightDips)
            : StripGeometry.ComputeDocked(bounds, workArea, dpi, stripGapDips, stripHeightDips);

    public static List<TabMember> UpdateMemberActivation(
        IReadOnlyList<TabMember> members,
        WindowIdentity previousActive,
        WindowIdentity nextActive,
        PixelRect sharedBounds,
        bool minimizePrevious)
    {
        List<TabMember> result = new(members.Count);
        for (int i = 0; i < members.Count; i++)
        {
            TabMember m = members[i];
            if (m.Identity == nextActive)
            {
                result.Add(m with { Bounds = sharedBounds, IsMinimized = false });
            }
            else if (m.Identity == previousActive)
            {
                result.Add(m with { IsMinimized = minimizePrevious });
            }
            else
            {
                result.Add(m);
            }
        }

        return result;
    }

    public static AppState ReplaceGroup(AppState state, TabGroup updated) =>
        state with { Groups = [.. state.Groups.Select(g => g.Id == updated.Id ? updated : g)] };

    public static void RestoreAndStackInactive(
        List<TabMember> members,
        WindowIdentity active,
        PixelRect activeBounds,
        List<EffectCommand> commands)
    {
        for (int i = 0; i < members.Count; i++)
        {
            if (members[i].Identity == active)
            {
                continue;
            }

            if (members[i].IsMinimized)
            {
                members[i] = members[i] with { IsMinimized = false, Bounds = activeBounds };
                // Coordinator stacks minimized windows behind the active tab once restoration finishes.
                commands.Add(new RestoreInactiveCommand(members[i].Identity, activeBounds));
            }
            else
            {
                members[i] = members[i] with { Bounds = activeBounds };
                commands.Add(new StackBehindCommand(members[i].Identity, active, activeBounds));
            }
        }
    }

    private static bool IsWithinTolerance(PixelRect a, PixelRect b, int tolerancePx) =>
        Math.Abs(a.Left - b.Left) <= tolerancePx
        && Math.Abs(a.Top - b.Top) <= tolerancePx
        && Math.Abs(a.Right - b.Right) <= tolerancePx
        && Math.Abs(a.Bottom - b.Bottom) <= tolerancePx;

    private static List<TabMember> ReplaceMemberBounds(
        IReadOnlyList<TabMember> members,
        WindowIdentity target,
        PixelRect bounds,
        uint dpi,
        PixelRect workArea) =>
        [.. members.Select(m => m.Identity == target ? m with { Bounds = bounds, Dpi = dpi, WorkArea = workArea } : m)];
}
