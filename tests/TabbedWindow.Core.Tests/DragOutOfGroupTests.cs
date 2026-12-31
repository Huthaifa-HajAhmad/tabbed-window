using TabbedWindow.Core;
using Xunit;

namespace TabbedWindow.Core.Tests;

public sealed class DragOutOfGroupTests
{
    [Fact]
    public void WhenTheDraggedTabJoinsAnotherGroup_TheOldGroupIsNoLongerDragging()
    {
        PixelRect area = new(0, 0, 1920, 1040), bounds = new(200, 200, 1000, 800);
        TabMember Member(int n) => new(new((nint)n, (uint)n, n), $"W{n}", bounds, 96, area);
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
}
