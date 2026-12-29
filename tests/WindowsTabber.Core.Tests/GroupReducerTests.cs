using WindowsTabber.Core;
using Xunit;

namespace WindowsTabber.Core.Tests;

public sealed class GroupReducerTests
{
    private static readonly WindowIdentity WinA = new(0x101, 1001, 10);
    private static readonly WindowIdentity WinB = new(0x102, 1002, 20);
    private static readonly WindowIdentity WinC = new(0x103, 1003, 30);
    private static readonly PixelRect WorkArea = new(0, 0, 1920, 1040);
    private static readonly PixelRect RectA = new(200, 200, 1000, 800);
    private static readonly PixelRect RectB = new(300, 250, 1100, 850);

    private static TabMember Member(WindowIdentity id, string title, PixelRect rect) =>
        new(id, title, rect, 96, WorkArea);

    [Fact]
    public void GroupWindows_ModeA_CreatesGroupAndStacksInactiveBehind()
    {
        AppState initial = AppState.Create(InactiveWindowMode.Stacked);
        ReduceResult result = GroupReducer.Reduce(
            initial,
            new GroupWindowsRequested(Member(WinA, "App A", RectA), Member(WinB, "App B", RectB)));

        TabGroup group = Assert.Single(result.State.Groups);
        Assert.Equal(WinA, group.ActiveWindow);
        Assert.Equal(2, group.Members.Count);
        Assert.Contains(result.Commands, cmd => cmd is CreateStripCommand c && c.GroupId == group.Id);
        Assert.Contains(result.Commands, cmd => cmd is StackBehindCommand s && s.Inactive == WinB && s.Active == WinA);
        Assert.DoesNotContain(result.Commands, cmd => cmd is MinimizeWindowCommand);
    }

    [Fact]
    public void GroupWindows_ModeC_MinimizesInactiveImmediately()
    {
        AppState initial = AppState.Create(InactiveWindowMode.AlwaysMinimized);
        ReduceResult result = GroupReducer.Reduce(
            initial,
            new GroupWindowsRequested(Member(WinA, "App A", RectA), Member(WinB, "App B", RectB)));

        Assert.Contains(result.Commands, cmd => cmd is MinimizeWindowCommand m && m.Target == WinB);
        Assert.DoesNotContain(result.Commands, cmd => cmd is StackBehindCommand);
    }

    [Fact]
    public void ModeB_MinimizesOnDragStart_AndRestoresBehindOnDragEnd()
    {
        AppState grouped = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.StackedMinimizeOnDrag),
            new GroupWindowsRequested(Member(WinA, "App A", RectA), Member(WinB, "App B", RectB))).State;

        ReduceResult start = GroupReducer.Reduce(grouped, new DragStarted(WinA));
        Assert.Contains(start.Commands, cmd => cmd is MinimizeWindowCommand m && m.Target == WinB);

        ReduceResult end = GroupReducer.Reduce(start.State, new DragEnded(WinA, new PixelRect(260, 220, 1060, 820), 96, WorkArea));
        Assert.Contains(end.Commands, cmd => cmd is RestoreInactiveCommand r && r.Target == WinB);
        Assert.DoesNotContain(end.Commands, cmd => cmd is StackBehindCommand s && s.Inactive == WinB);
    }

    [Fact]
    public void GroupWindows_IncomingAlreadyInAnotherGroup_MovesWithoutDuplicates()
    {
        AppState first = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.Stacked),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;

        ReduceResult second = GroupReducer.Reduce(
            first,
            new GroupWindowsRequested(Member(WinC, "C", RectA), Member(WinB, "B", RectB)));

        TabGroup group = Assert.Single(second.State.Groups);
        Assert.Equal([WinC, WinB], group.Members.Select(m => m.Identity).ToArray());
        Assert.Contains(second.Commands, cmd => cmd is DestroyStripCommand);
    }

    [Fact]
    public void GroupWindows_DroppedOntoExistingGroup_AddsThirdMember()
    {
        AppState first = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.Stacked),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;

        ReduceResult second = GroupReducer.Reduce(
            first,
            new GroupWindowsRequested(Member(WinB, "B", RectB), Member(WinC, "C", RectA)));

        TabGroup group = Assert.Single(second.State.Groups);
        Assert.Equal([WinA, WinB, WinC], group.Members.Select(m => m.Identity).ToArray());
    }

    [Fact]
    public void GroupWindows_SameGroupDrop_IsNoOp()
    {
        AppState first = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.Stacked),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;

        ReduceResult second = GroupReducer.Reduce(
            first,
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB)));

        Assert.Same(first, second.State);
        Assert.Empty(second.Commands);
    }

    [Fact]
    public void SwitchTab_CommitsOnlyAfterForegroundConfirmation()
    {
        AppState grouped = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.Stacked),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        Guid groupId = grouped.Groups[0].Id;

        ReduceResult requested = GroupReducer.Reduce(grouped, new SwitchTabRequested(groupId, WinB));
        Assert.Equal(WinA, requested.State.Groups[0].ActiveWindow);
        Assert.Contains(requested.Commands, cmd => cmd is ActivateWindowCommand a && a.Target == WinB);

        ReduceResult failed = GroupReducer.Reduce(requested.State, new TabActivationFailed(groupId, WinB));
        Assert.Equal(WinA, failed.State.Groups[0].ActiveWindow);

        ReduceResult confirmed = GroupReducer.Reduce(requested.State, new WindowActivated(WinB));
        Assert.Equal(WinB, confirmed.State.Groups[0].ActiveWindow);
        Assert.Contains(confirmed.Commands, cmd => cmd is StackBehindCommand s && s.Inactive == WinA && s.Active == WinB);
    }

    [Fact]
    public void ActiveWindowMoved_UpdatesStrip_AndIgnoresUnchangedBounds()
    {
        AppState grouped = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.Stacked),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;

        ReduceResult same = GroupReducer.Reduce(grouped, new WindowBoundsChanged(WinA, RectA, 96, WorkArea));
        Assert.Empty(same.Commands);

        PixelRect movedRect = new(240, 210, 1040, 810);
        ReduceResult moved = GroupReducer.Reduce(grouped, new WindowBoundsChanged(WinA, movedRect, 96, WorkArea));
        Assert.Contains(moved.Commands, cmd => cmd is MoveStripCommand m && m.Bounds == new PixelRect(240, 174, 1040, 210));
    }

    [Fact]
    public void DetachOrDestroy_DissolvesTwoMemberGroupAndRestoresSurvivor()
    {
        AppState grouped = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.AlwaysMinimized),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        Guid groupId = grouped.Groups[0].Id;

        ReduceResult detached = GroupReducer.Reduce(grouped, new DetachTabRequested(groupId, WinA));
        Assert.Empty(detached.State.Groups);
        Assert.Contains(detached.Commands, cmd => cmd is DestroyStripCommand d && d.GroupId == groupId);
        Assert.Contains(detached.Commands, cmd => cmd is RestoreWindowCommand r && r.Target == WinB);

        ReduceResult destroyed = GroupReducer.Reduce(grouped, new WindowDestroyed(WinA));
        Assert.Empty(destroyed.State.Groups);
        Assert.Contains(destroyed.Commands, cmd => cmd is RestoreWindowCommand r && r.Target == WinB);
    }

    [Fact]
    public void GroupMaximizeAndRestore_PreservesAndRevertsOriginalBounds()
    {
        AppState grouped = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.Stacked),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        Guid groupId = grouped.Groups[0].Id;

        ReduceResult maximized = GroupReducer.Reduce(grouped, new ToggleGroupMaximizeRequested(groupId, WorkArea, 96));
        Assert.Equal(GroupDisplayMode.GroupMaximized, maximized.State.Groups[0].DisplayMode);
        Assert.Equal(RectA, maximized.State.Groups[0].SavedRestoreRect);
        Assert.Contains(maximized.Commands, cmd => cmd is MoveWindowCommand m && m.Bounds == new PixelRect(0, 36, 1920, 1040));

        ReduceResult restored = GroupReducer.Reduce(maximized.State, new ToggleGroupMaximizeRequested(groupId, WorkArea, 96));
        Assert.Equal(GroupDisplayMode.Normal, restored.State.Groups[0].DisplayMode);
        Assert.Null(restored.State.Groups[0].SavedRestoreRect);
        Assert.Contains(restored.Commands, cmd => cmd is MoveWindowCommand m && m.Bounds == RectA);
    }

    [Fact]
    public void Fullscreen_HidesStripUntilExit()
    {
        AppState grouped = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.Stacked),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;

        ReduceResult entered = GroupReducer.Reduce(grouped, new FullscreenChanged(WinA, true));
        Assert.Equal(GroupDisplayMode.FullscreenHidden, entered.State.Groups[0].DisplayMode);
        Assert.Contains(entered.Commands, cmd => cmd is HideStripCommand);

        ReduceResult exited = GroupReducer.Reduce(entered.State, new FullscreenChanged(WinA, false));
        Assert.Equal(GroupDisplayMode.Normal, exited.State.Groups[0].DisplayMode);
        Assert.Contains(exited.Commands, cmd => cmd is ShowStripCommand);
    }

    [Fact]
    public void RemoveActiveTab_FromThreeMemberMinimizedGroup_RestoresAndReanchorsPromotedTab()
    {
        AppState state = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.AlwaysMinimized),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        state = GroupReducer.Reduce(state, new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinC, "C", RectA))).State;
        Guid groupId = state.Groups[0].Id;

        ReduceResult removed = GroupReducer.Reduce(state, new DetachTabRequested(groupId, WinA));
        TabGroup group = Assert.Single(removed.State.Groups);
        Assert.Equal(WinB, group.ActiveWindow);
        Assert.False(group.ActiveMember.IsMinimized);
        Assert.Contains(removed.Commands, cmd => cmd is RestoreWindowCommand r && r.Target == WinB);
        Assert.Contains(removed.Commands, cmd => cmd is MoveStripCommand m && m.AnchorWindow == WinB);
        Assert.Contains(removed.Commands, cmd => cmd is ActivateWindowCommand a && a.Target == WinB);
    }

    [Fact]
    public void GroupWindows_WritesJournalBeforeMutatingWindowCommands()
    {
        ReduceResult result = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.AlwaysMinimized),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB)));

        int journalIdx = -1;
        int firstMutateIdx = -1;
        for (int i = 0; i < result.Commands.Count; i++)
        {
            if (result.Commands[i] is WriteJournalCommand && journalIdx < 0) { journalIdx = i; }
            if (result.Commands[i] is MoveWindowCommand or StackBehindCommand or MinimizeWindowCommand && firstMutateIdx < 0) { firstMutateIdx = i; }
        }

        Assert.True(journalIdx >= 0, "Expected a WriteJournalCommand.");
        Assert.True(firstMutateIdx >= 0, "Expected a window mutation command.");
        Assert.True(journalIdx < firstMutateIdx, "Journal must be written before mutating windows.");
    }

    [Fact]
    public void DissolveGroup_AfterMaximizeThenFullscreen_RestoresSavedRect()
    {
        AppState state = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.Stacked),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        Guid groupId = state.Groups[0].Id;
        state = GroupReducer.Reduce(state, new ToggleGroupMaximizeRequested(groupId, WorkArea, 96)).State;
        state = GroupReducer.Reduce(state, new FullscreenChanged(WinA, true)).State;

        ReduceResult dissolved = GroupReducer.Reduce(state, new DetachTabRequested(groupId, WinB));
        Assert.Contains(dissolved.Commands, cmd => cmd is MoveWindowCommand m && m.Target == WinA && m.Bounds == RectA);
    }

    [Fact]
    public void ToggleMaximize_WhileFullscreen_IsIgnored()
    {
        AppState state = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.Stacked),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        Guid groupId = state.Groups[0].Id;
        state = GroupReducer.Reduce(state, new FullscreenChanged(WinA, true)).State;

        ReduceResult ignored = GroupReducer.Reduce(state, new ToggleGroupMaximizeRequested(groupId, WorkArea, 96));
        Assert.Same(state, ignored.State);
        Assert.Empty(ignored.Commands);
    }

    [Fact]
    public void ManualBoundsChange_WhileGroupMaximized_ExitsToNormalMode()
    {
        AppState state = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.Stacked),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        Guid groupId = state.Groups[0].Id;
        state = GroupReducer.Reduce(state, new ToggleGroupMaximizeRequested(groupId, WorkArea, 96)).State;

        PixelRect dragged = new(120, 120, 920, 720);
        ReduceResult moved = GroupReducer.Reduce(state, new WindowBoundsChanged(WinA, dragged, 96, WorkArea));
        Assert.Equal(GroupDisplayMode.Normal, moved.State.Groups[0].DisplayMode);
        Assert.Null(moved.State.Groups[0].SavedRestoreRect);
    }
}
