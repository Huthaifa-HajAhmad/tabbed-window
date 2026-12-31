using TabbedWindow.Core;
using Xunit;

namespace TabbedWindow.Core.Tests;

/// <summary>Dragging a tab from one strip to another.</summary>
public sealed class MoveTabToGroupTests
{
    private static readonly WindowIdentity s_a = new(1, 1, 1), s_b = new(2, 2, 2), s_c = new(3, 3, 3), s_x = new(8, 8, 8), s_y = new(9, 9, 9);
    private static readonly PixelRect s_area = new(0, 0, 1920, 1040), s_left = new(100, 200, 700, 800), s_right = new(900, 200, 1600, 800);

    [Fact]
    public void ABackgroundTab_MovesWithItsNameAndColor_AndIsShownInTheOtherGroup()
    {
        AppState state = TwoGroups();
        (Guid from, Guid to) = (state.Groups[0].Id, state.Groups[1].Id);
        state = Next(state, new SetTabCustomTitleRequested(from, s_c, "Mine"));
        state = Next(state, new SetTabAccentColorRequested(from, s_c, "FF0000"));

        ReduceResult moved = GroupReducer.Reduce(state, new MoveTabToGroupRequested(s_c, to, InsertIndex: 1));

        Assert.Equal([s_a, s_b], Ids(moved.State, from));
        Assert.Equal([s_x, s_c, s_y], Ids(moved.State, to));
        TabMember tab = moved.State.FindGroupById(to)!.FindMember(s_c)!;
        Assert.Equal(("Mine", state.FindGroupById(from)!.FindMember(s_c)!.AccentColorHex), (tab.CustomTitle, tab.AccentColorHex));
        Assert.Equal(s_c, moved.State.FindGroupById(to)!.PendingActiveWindow);
        // The normal switch restores the minimized window at its new place. Showing it earlier would flash at the old one.
        Assert.DoesNotContain(new RestoreWindowCommand(s_c), moved.Commands);
        Assert.Equal([new ActivateWindowCommand(s_c)], moved.Commands.OfType<ActivateWindowCommand>());
        Assert.Equal(to, moved.State.LastUsedGroupId);
    }

    [Fact]
    public void TheVisibleTab_LeavesTheNextTabInItsPlace()
    {
        AppState state = TwoGroups();
        (Guid from, Guid to) = (state.Groups[0].Id, state.Groups[1].Id);

        ReduceResult moved = GroupReducer.Reduce(state, new MoveTabToGroupRequested(s_a, to, null));

        Assert.Equal([s_x, s_y, s_a], Ids(moved.State, to));
        Assert.Equal(s_b, moved.State.FindGroupById(from)!.ActiveWindow);
        Assert.Contains(new RestoreWindowCommand(s_b), moved.Commands);
        Assert.Contains(new MoveWindowCommand(s_a, s_right), moved.Commands);
        Assert.Equal([new ActivateWindowCommand(s_a)], moved.Commands.OfType<ActivateWindowCommand>());
    }

    [Fact]
    public void AGroupOfTwo_EndsWhenOneTabMoves()
    {
        AppState state = TwoGroups();
        Guid ended = state.Groups[1].Id;

        ReduceResult moved = GroupReducer.Reduce(state, new MoveTabToGroupRequested(s_x, state.Groups[0].Id, 0));

        Assert.Equal([s_x, s_a, s_b, s_c], Assert.Single(moved.State.Groups).Members.Select(m => m.Identity));
        Assert.Contains(new DestroyStripCommand(ended), moved.Commands);
        Assert.Contains(new RestoreWindowCommand(s_y), moved.Commands);
        Assert.Empty(moved.State.EndedGroups);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOpenDialogInEitherGroup_StopsTheMove(bool inSource)
    {
        AppState state = TwoGroups();
        state = Next(state, new ModalStateChanged(inSource ? s_a : s_x, true));

        ReduceResult moved = GroupReducer.Reduce(state, new MoveTabToGroupRequested(s_c, state.Groups[1].Id, null));

        Assert.Equal(state.Groups, moved.State.Groups);
        Assert.IsType<ModalBlockedFeedbackCommand>(Assert.Single(moved.Commands));
    }

    [Fact]
    public void AnUnknownWindowOrTheSameGroup_ChangesNothing()
    {
        AppState state = TwoGroups();

        Assert.Empty(GroupReducer.Reduce(state, new MoveTabToGroupRequested(s_a, state.Groups[0].Id, 1)).Commands);
        Assert.Empty(GroupReducer.Reduce(state, new MoveTabToGroupRequested(s_a, Guid.NewGuid(), 1)).Commands);
        Assert.Empty(GroupReducer.Reduce(state, new MoveTabToGroupRequested(new(77, 7, 7), state.Groups[0].Id, 1)).Commands);
    }

    [Fact]
    public void DraggingTheWindowItself_AlsoKeepsNameAndColor()
    {
        AppState state = TwoGroups();
        state = Next(state, new SetTabCustomTitleRequested(state.Groups[0].Id, s_a, "Mine"));

        state = Next(state, new GroupWindowsRequested(Member(s_x, s_right), Member(s_a, s_left), ActivateIncoming: true));

        Assert.Equal("Mine", state.FindGroupByWindow(s_x)!.FindMember(s_a)!.CustomTitle);
    }

    private static AppState TwoGroups()
    {
        AppState state = Next(AppState.Create(), new GroupWindowsRequested(Member(s_a, s_left), Member(s_b, s_left)));
        state = Next(state, new GroupWindowsRequested(Member(s_a, s_left), Member(s_c, s_left)));
        return Next(state, new GroupWindowsRequested(Member(s_x, s_right), Member(s_y, s_right)));
    }

    private static IEnumerable<WindowIdentity> Ids(AppState state, Guid group) => state.FindGroupById(group)!.Members.Select(m => m.Identity);
    private static TabMember Member(WindowIdentity id, PixelRect bounds) => new(id, $"W{id.Hwnd}", bounds, 96, s_area);
    private static AppState Next(AppState state, WindowEvent evt) => GroupReducer.Reduce(state, evt).State;
}
