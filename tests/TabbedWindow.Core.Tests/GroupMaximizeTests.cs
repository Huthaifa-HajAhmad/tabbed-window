using TabbedWindow.Core;
using Xunit;

namespace TabbedWindow.Core.Tests;

public sealed class GroupMaximizeTests
{
    private static readonly WindowIdentity s_a = new(0x101, 1001, 10), s_b = new(0x102, 1002, 20), s_c = new(0x103, 1003, 30), s_d = new(0x104, 1004, 40);
    private static readonly PixelRect s_area = new(0, 0, 1920, 1040), s_bounds = new(200, 200, 1000, 800);

    [Fact]
    public void EveryWayInAndOutOfMaximize_TellsTheStrip()
    {
        AppState state = Group(s_a, s_b);
        TabGroup group = state.Groups[0];

        ReduceResult maximized = GroupReducer.Reduce(state, new ToggleGroupMaximizeRequested(group.Id, s_area, 96));
        ReduceResult byWindows = GroupReducer.Reduce(state, new NativeMaximizeObserved(group.ActiveWindow, s_bounds, s_area, 96));
        ReduceResult restored = GroupReducer.Reduce(maximized.State, new ToggleGroupMaximizeRequested(group.Id, s_area, 96));
        ReduceResult dragged = GroupReducer.Reduce(maximized.State, new WindowBoundsChanged(group.ActiveWindow, s_bounds, 96, s_area));

        Assert.All([maximized, byWindows, restored, dragged], r => Assert.Single(r.Commands.OfType<UpdateStripTabsCommand>()));
    }

    [Fact]
    public void MovingANormalGroup_DoesNotRedrawItsTabs()
    {
        AppState state = Group(s_a, s_b);

        ReduceResult moved = GroupReducer.Reduce(state, new WindowBoundsChanged(state.Groups[0].ActiveWindow, s_bounds with { Left = 220 }, 96, s_area));

        Assert.Empty(moved.Commands.OfType<UpdateStripTabsCommand>());
    }

    [Fact]
    public void JoiningAMaximizedWindow_MakesAMaximizedGroup_ThatRestoresToTheSizeOfTheNewTab()
    {
        AppState state = GroupReducer.Reduce(AppState.Create(), new GroupWindowsRequested(Member(s_a, s_area), Member(s_b, s_bounds), ActivateIncoming: true)).State;
        TabGroup group = state.Groups.Single();

        Assert.Equal(GroupDisplayMode.GroupMaximized, group.DisplayMode);
        Assert.Equal(s_bounds, group.SavedRestoreRect);
        Assert.Equal(new PixelRect(0, 36, 1920, 1040), group.ActiveMember.Bounds);
    }

    [Fact]
    public void TwoMaximizedWindows_RestoreToASmallerSizeInsideTheScreen()
    {
        PixelRect restore = GroupReducer.Reduce(AppState.Create(), new GroupWindowsRequested(Member(s_a, s_area), Member(s_b, s_area), ActivateIncoming: true)).State.Groups.Single().SavedRestoreRect!.Value;

        Assert.True(restore.Left > s_area.Left && restore.Top > s_area.Top && restore.Right < s_area.Right && restore.Bottom < s_area.Bottom);
    }

    [Fact]
    public void RestoringToTheTopOfTheScreen_LeavesRoomForTheStrip()
    {
        AppState state = Group(s_a, s_b);
        TabGroup group = state.Groups[0];
        state = GroupReducer.Reduce(state, new NativeMaximizeObserved(group.ActiveWindow, new PixelRect(100, 0, 900, 600), s_area, 96)).State;

        ReduceResult restored = GroupReducer.Reduce(state, new ToggleGroupMaximizeRequested(group.Id, s_area, 96));

        PixelRect window = restored.State.Groups[0].ActiveMember.Bounds;
        Assert.Equal(36, window.Top);
        Assert.Contains(new MoveWindowCommand(group.ActiveWindow, window), restored.Commands);
    }

    [Fact]
    public void AWindowWithAnOpenDialog_StaysInItsGroup_WhenItIsDroppedOnAnotherOne()
    {
        AppState state = Group(s_a, s_b);
        state = GroupReducer.Reduce(state, new ModalStateChanged(state.Groups[0].ActiveWindow, true)).State;

        AppState after = GroupReducer.Reduce(state, new GroupWindowsRequested(Member(s_c, s_bounds), Member(s_a, s_bounds), ActivateIncoming: true)).State;

        Assert.Equal(1, after.Groups.Count(g => g.FindMember(s_a) is not null));
        Assert.Equal(state.Groups[0].Id, after.FindGroupByWindow(s_a)!.Id);
    }

    [Fact]
    public void ClosingTheActiveTab_ShowsTheTabThatTheUserJustChose()
    {
        AppState state = Group(s_a, s_b);
        foreach (WindowIdentity next in new[] { s_c, s_d }) { state = GroupReducer.Reduce(state, new GroupWindowsRequested(Member(s_a, s_bounds), Member(next, s_bounds))).State; }
        state = GroupReducer.Reduce(state, new SwitchTabRequested(state.Groups[0].Id, s_d)).State;

        Assert.Equal(s_d, GroupReducer.Reduce(state, new WindowDestroyed(s_a)).State.Groups[0].ActiveWindow);
    }

    private static AppState Group(WindowIdentity a, WindowIdentity b) => GroupReducer.Reduce(AppState.Create(), new GroupWindowsRequested(Member(a, s_bounds), Member(b, s_bounds))).State;
    private static TabMember Member(WindowIdentity id, PixelRect bounds) => new(id, "Title", bounds, 96, s_area);
}
