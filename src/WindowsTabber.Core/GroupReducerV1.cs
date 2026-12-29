namespace WindowsTabber.Core;

/// <summary>
/// Phase 2 reducer transitions for pinned tabs, custom tab titles/accent colors,
/// compact strip height, and opt-in auto-grouping rule tags and undo.
/// </summary>
internal static class GroupReducerV1
{
    public static AppState HandleSetTabPinned(AppState state, SetTabPinnedRequested evt, List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupById(evt.GroupId);
        if (group is null) { return state; }
        int index = GroupReducerExtended.FindMemberIndex(group.Members, evt.Window);
        if (index < 0 || group.Members[index].IsPinned == evt.IsPinned) { return state; }

        List<TabMember> members = [.. group.Members];
        TabMember item = members[index] with { IsPinned = evt.IsPinned };
        members.RemoveAt(index);

        int pinnedBefore = CountLeadingPinned(members);
        members.Insert(pinnedBefore, item);

        TabGroup updated = group with { Members = members };
        AppState next = GroupReducerActions.ReplaceGroup(state, updated);
        commands.Add(new WriteJournalCommand(next.Groups));
        commands.Add(new UpdateStripTabsCommand(updated.Id, updated.Members, updated.ActiveWindow));
        return next;
    }

    public static AppState HandleSetCustomTitle(AppState state, SetTabCustomTitleRequested evt, List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupById(evt.GroupId);
        if (group is null || group.FindMember(evt.Window) is not { } member) { return state; }

        string? normalized = string.IsNullOrWhiteSpace(evt.CustomTitle) ? null : evt.CustomTitle.Trim();
        if (member.CustomTitle == normalized) { return state; }

        List<TabMember> members = [.. group.Members.Select(m => m.Identity == evt.Window ? m with { CustomTitle = normalized } : m)];
        TabGroup updated = group with { Members = members };
        AppState next = GroupReducerActions.ReplaceGroup(state, updated);
        commands.Add(new WriteJournalCommand(next.Groups));
        commands.Add(new UpdateStripTabsCommand(updated.Id, updated.Members, updated.ActiveWindow));
        return next;
    }

    public static AppState HandleSetAccentColor(AppState state, SetTabAccentColorRequested evt, List<EffectCommand> commands)
    {
        TabGroup? group = state.FindGroupById(evt.GroupId);
        if (group is null || group.FindMember(evt.Window) is not { } member) { return state; }

        string? normalized = TabColorValidator.TryNormalizeHex(evt.AccentColorHex, out string? hex) ? hex : null;
        if (member.AccentColorHex == normalized) { return state; }

        List<TabMember> members = [.. group.Members.Select(m => m.Identity == evt.Window ? m with { AccentColorHex = normalized } : m)];
        TabGroup updated = group with { Members = members };
        AppState next = GroupReducerActions.ReplaceGroup(state, updated);
        commands.Add(new WriteJournalCommand(next.Groups));
        commands.Add(new UpdateStripTabsCommand(updated.Id, updated.Members, updated.ActiveWindow));
        return next;
    }

    public static AppState HandleStripHeightChanged(AppState state, StripHeightChanged evt, List<EffectCommand> commands)
    {
        int clamped = evt.StripHeightDips <= StripGeometry.CompactStripHeightDips
            ? StripGeometry.CompactStripHeightDips
            : StripGeometry.StripHeightDips;
        if (state.StripHeightDips == clamped) { return state; }

        AppState next = state with { StripHeightDips = clamped };
        List<TabGroup> updatedGroups = new(state.Groups.Count);
        for (int i = 0; i < state.Groups.Count; i++)
        {
            TabGroup group = state.Groups[i];
            TabMember active = group.ActiveMember;
            StripPlacementResult placement = GroupReducerActions.ComputeStripForGroup(
                group, active.Bounds, active.Dpi, active.WorkArea, state.StripGapDips, clamped);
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

    public static AppState HandleAutoGroupWindow(AppState state, AutoGroupWindowRequested evt, List<EffectCommand> commands)
    {
        TabMember taggedIncoming = evt.Incoming with
        {
            AutoGroupedRuleId = evt.RuleId,
            AutoGroupedRuleName = evt.RuleName
        };
        return GroupReducerGrouping.HandleGroupWindows(
            state,
            new GroupWindowsRequested(evt.Target, taggedIncoming, ActivateIncoming: false),
            commands);
    }

    public static int CountLeadingPinned(IReadOnlyList<TabMember> members)
    {
        int count = 0;
        while (count < members.Count && members[count].IsPinned)
        {
            count++;
        }

        return count;
    }

    public static List<TabMember> NormalizePinnedPrefix(IReadOnlyList<TabMember> members)
    {
        List<TabMember> pinned = [];
        List<TabMember> unpinned = [];
        for (int i = 0; i < members.Count; i++)
        {
            if (members[i].IsPinned) { pinned.Add(members[i]); }
            else { unpinned.Add(members[i]); }
        }

        pinned.AddRange(unpinned);
        return pinned;
    }
}
