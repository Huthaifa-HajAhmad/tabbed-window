using TabbedWindow.Core;
using TabbedWindow.Platform;

namespace TabbedWindow.Agent;

/// <summary>Finds the newest group that the user ended and that can still come back.</summary>
internal static class GroupReopener
{
    /// <summary>Returns null when no ended group has two windows left that are open and not in another group.</summary>
    public static ReopenGroupRequested? CreateRequest(AppState state, Func<nint, TabMember?> buildMember)
    {
        foreach (TabGroup ended in state.EndedGroups.Reverse())
        {
            List<TabMember> open =
            [
                .. ended.Members.Select(m => m.Identity)
                    .Where(id => state.FindGroupByWindow(id) is null && WindowInspector.TryGetIdentity(id.Hwnd) == id)
                    .Select(id => buildMember(id.Hwnd)).OfType<TabMember>()
            ];
            if (open.Count >= 2) { return new ReopenGroupRequested(ended, open); }
        }

        return null;
    }
}
