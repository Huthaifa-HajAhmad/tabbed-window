using TabbedWindow.Core;
using Xunit;

namespace TabbedWindow.Core.Tests;

public sealed class DragOutOfGroupTests
{
    [Fact]
    public void WhenTheDraggedTabJoinsAnotherGroup_TheOldGroupIsNoLongerDragging()
    {
        AppState state = AppState.Create();
        foreach ((int target, int incoming) in new[] { (1, 2), (1, 3), (4, 5) })
        {
            state = GroupReducer.Reduce(state, new GroupWindowsRequested(Member(target), Member(incoming))).State;
        }

        Guid oldGroup = state.Groups[0].Id;
        WindowIdentity dragged = state.Groups[0].ActiveWindow;
        state = GroupReducer.Reduce(state, new DragStarted(dragged)).State;
        Assert.True(state.FindGroupById(oldGroup)!.IsDragging);

        state = GroupReducer.Reduce(state, new GroupWindowsRequested(Member(4), state.FindGroupById(oldGroup)!.ActiveMember, ActivateIncoming: true)).State;

        Assert.False(state.FindGroupById(oldGroup)!.IsDragging);
    }

    // In this mode the drag minimizes the other tabs, and its end normally brings them back.
    [Fact]
    public void WhenTheDraggedTabJoinsAnotherGroup_TheTabsLeftBehindAreStackedAgain()
    {
        AppState state = ThreeTabs(InactiveWindowMode.StackedMinimizeOnDrag);
        WindowIdentity dragged = state.Groups[0].ActiveWindow;
        state = GroupReducer.Reduce(state, new DragStarted(dragged)).State;
        Assert.Equal(2, state.Groups[0].Members.Count(m => m.IsMinimized));

        state = GroupReducer.Reduce(state, new GroupWindowsRequested(Member(4), state.Groups[0].ActiveMember, ActivateIncoming: true)).State;

        TabGroup left = state.Groups.Single(g => g.Members.All(m => m.Identity != dragged));
        Assert.Equal(2, left.Members.Count);
        Assert.DoesNotContain(left.Members, m => m.IsMinimized);
    }

    [Fact]
    public void WhenTheActiveTabCloses_TheTabThatWasChosenNext_IsNoLongerPending()
    {
        AppState state = ThreeTabs(InactiveWindowMode.AlwaysMinimized);
        WindowIdentity active = state.Groups[0].ActiveWindow, chosen = state.Groups[0].Members[^1].Identity;
        state = GroupReducer.Reduce(state, new SwitchTabRequested(state.Groups[0].Id, chosen)).State;

        TabGroup after = GroupReducer.Reduce(state, new WindowDestroyed(active)).State.Groups[0];

        Assert.Equal(chosen, after.ActiveWindow);
        Assert.Null(after.PendingActiveWindow);
    }

    [Fact]
    public void WhenOnlyTheChosenTabIsLeft_ItStillComesToTheFront()
    {
        AppState state = GroupReducer.Reduce(AppState.Create(), new GroupWindowsRequested(Member(1), Member(2))).State;
        WindowIdentity active = state.Groups[0].ActiveWindow, chosen = state.Groups[0].Members[^1].Identity;
        state = GroupReducer.Reduce(state, new SwitchTabRequested(state.Groups[0].Id, chosen)).State;

        ReduceResult ended = GroupReducer.Reduce(state, new WindowDestroyed(active));

        Assert.Empty(ended.State.Groups);
        Assert.Contains(new ActivateWindowCommand(chosen), ended.Commands);
    }

    private static TabMember Member(int n) => new(new((nint)n, (uint)n, n), $"W{n}", new PixelRect(200, 200, 1000, 800), 96, new PixelRect(0, 0, 1920, 1040));

    private static AppState ThreeTabs(InactiveWindowMode mode)
    {
        AppState state = AppState.Create(mode);
        foreach (int incoming in new[] { 2, 3 }) { state = GroupReducer.Reduce(state, new GroupWindowsRequested(Member(1), Member(incoming))).State; }
        return state;
    }
}
