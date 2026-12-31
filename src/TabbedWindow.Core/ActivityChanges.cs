namespace TabbedWindow.Core;

public readonly record struct ActivityChange(ActivityKind Kind, WindowIdentity? Window, int? Count);

/// <summary>Finds what an event changed for the user, by comparing the groups before and after it.</summary>
public static class ActivityChanges
{
    public static IReadOnlyList<ActivityChange> Find(AppState before, AppState after, WindowEvent evt)
    {
        if (evt is TabActivationFailed failed) { return [new(ActivityKind.SwitchFailed, failed.Target, null)]; }
        // A window that is being moved sends these many times per second, and they never change a group's tabs.
        if (evt is WindowBoundsChanged or TitleChanged || ReferenceEquals(before.Groups, after.Groups)) { return []; }

        List<ActivityChange> changes = [];
        foreach (TabGroup group in after.Groups)
        {
            if (before.FindGroupById(group.Id) is { } earlier) { CompareTabs(earlier, group, evt, changes); }
            else { changes.Add(new(evt is RecoverGroupRequested or ReopenGroupRequested ? ActivityKind.GroupRestored : ActivityKind.GroupCreated, null, group.Members.Count)); }
        }

        foreach (TabGroup group in before.Groups.Where(g => after.FindGroupById(g.Id) is null))
        {
            if (evt is WindowDestroyed closed && group.FindMember(closed.Window) is not null) { changes.Add(new(ActivityKind.WindowClosed, closed.Window, null)); }
            changes.Add(new(ActivityKind.GroupEnded, null, group.Members.Count));
        }

        return changes;
    }

    private static void CompareTabs(TabGroup before, TabGroup after, WindowEvent evt, List<ActivityChange> changes)
    {
        int count = changes.Count;
        foreach (TabMember tab in after.Members)
        {
            TabMember? earlier = before.FindMember(tab.Identity);
            if (earlier is null)
            {
                changes.Add(new(evt is AutoGroupWindowRequested ? ActivityKind.TabAddedByRule : ActivityKind.TabAdded, tab.Identity, after.Members.Count));
            }
            else if (earlier.IsUnresponsive != tab.IsUnresponsive)
            {
                changes.Add(new(tab.IsUnresponsive ? ActivityKind.StoppedResponding : ActivityKind.RespondingAgain, tab.Identity, null));
            }
        }

        foreach (TabMember tab in before.Members.Where(m => after.FindMember(m.Identity) is null))
        {
            changes.Add(evt is WindowDestroyed ? new(ActivityKind.WindowClosed, tab.Identity, null) : new(ActivityKind.TabRemoved, tab.Identity, after.Members.Count));
        }

        // When a tab joins or leaves, another tab often comes to the front by itself. That is not worth a second line.
        if (changes.Count == count && before.ActiveWindow != after.ActiveWindow) { changes.Add(new(ActivityKind.TabSwitched, after.ActiveWindow, null)); }
    }
}
