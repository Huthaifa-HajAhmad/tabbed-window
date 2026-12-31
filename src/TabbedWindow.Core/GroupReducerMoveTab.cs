namespace TabbedWindow.Core;

/// <summary>Moves a tab directly from one group to another. The user drags it from strip to strip.</summary>
internal static class GroupReducerMoveTab
{
    public static AppState Handle(AppState state, MoveTabToGroupRequested evt, List<EffectCommand> commands)
    {
        if (state.FindGroupByWindow(evt.Window) is not { } source || state.FindGroupById(evt.TargetGroupId) is not { } target || source.Id == target.Id) { return state; }
        if (source.IsModalBlocked || target.IsModalBlocked)
        {
            TabGroup blocked = source.IsModalBlocked ? source : target;
            commands.Add(new ModalBlockedFeedbackCommand(blocked.Id, blocked.ActiveWindow));
            return state;
        }

        TabMember tab = source.FindMember(evt.Window)! with { AutoGroupedRuleId = null, AutoGroupedRuleName = null };
        // A minimized tab stays minimized here. The switch below restores it once, at its new place.
        state = GroupReducer.RemoveFromGroup(state, source.Id, evt.Window, isDestroyed: true, commands);
        // The moved tab comes to the front, not the tab that takes its place in the old group.
        commands.RemoveAll(c => c is ActivateWindowCommand);

        TabGroup joined = target with { Members = GroupReducerGrouping.InsertMember(target.Members, tab, evt.InsertIndex) };
        state = GroupReducerActions.ReplaceGroup(state, joined);
        commands.Add(new WriteJournalCommand(state.Groups));
        commands.Add(new UpdateStripTabsCommand(joined.Id, joined.Members, joined.ActiveWindow));
        return GroupReducer.HandleSwitchRequested(state, new SwitchTabRequested(joined.Id, evt.Window), commands);
    }
}
