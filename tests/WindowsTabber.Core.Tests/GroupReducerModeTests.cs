using WindowsTabber.Core;
using Xunit;

namespace WindowsTabber.Core.Tests;

public sealed class GroupReducerModeTests
{
    private static readonly WindowIdentity WinA = new(0x101, 1001, 10);
    private static readonly WindowIdentity WinB = new(0x102, 1002, 20);
    private static readonly PixelRect WorkArea = new(0, 0, 1920, 1040);
    private static readonly PixelRect RectA = new(200, 200, 760, 600);
    private static readonly PixelRect RectB = new(200, 200, 960, 680);

    private static TabMember Member(WindowIdentity id, string title, PixelRect rect) =>
        new(id, title, rect, 96, WorkArea);

    [Fact]
    public void ModeA_DragEnded_RestacksInactiveMembersAtFinalBounds()
    {
        AppState grouped = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.Stacked),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        PixelRect moved = new(280, 240, 840, 640);

        ReduceResult end = GroupReducer.Reduce(grouped, new DragEnded(WinA, moved, 96, WorkArea));

        Assert.Contains(end.Commands, cmd => cmd is StackBehindCommand s && s.Inactive == WinB && s.Active == WinA && s.Bounds == moved);
        Assert.Equal(moved, end.State.Groups[0].FindMember(WinB)!.Bounds);
    }

    [Fact]
    public void ModeB_DragEnded_RestoresInactiveWithoutActivation()
    {
        AppState grouped = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.StackedMinimizeOnDrag),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        AppState dragging = GroupReducer.Reduce(grouped, new DragStarted(WinA)).State;
        PixelRect moved = new(260, 220, 820, 620);

        ReduceResult end = GroupReducer.Reduce(dragging, new DragEnded(WinA, moved, 96, WorkArea));

        Assert.Contains(end.Commands, cmd => cmd is RestoreInactiveCommand r && r.Target == WinB && r.Bounds == moved);
        Assert.DoesNotContain(end.Commands, cmd => cmd is RestoreWindowCommand r && r.Target == WinB);
        Assert.DoesNotContain(end.Commands, cmd => cmd is StackBehindCommand s && s.Inactive == WinB);
        Assert.False(end.State.Groups[0].FindMember(WinB)!.IsMinimized);
        int journalIdx = end.Commands.ToList().FindIndex(cmd => cmd is WriteJournalCommand);
        int restoreIdx = end.Commands.ToList().FindIndex(cmd => cmd is RestoreInactiveCommand);
        Assert.True(journalIdx >= 0 && journalIdx < restoreIdx, "Journal must be emitted before restore command.");
        WriteJournalCommand journal = (WriteJournalCommand)end.Commands[journalIdx];
        TabMember recordedB = journal.Groups[0].FindMember(WinB)!;
        Assert.Equal(moved, recordedB.Bounds);
        Assert.False(recordedB.IsMinimized);
    }

    [Fact]
    public void SwitchTab_ForAlreadyActiveTab_ActivatesAndRaisesStrip()
    {
        AppState grouped = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.Stacked),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        Guid groupId = grouped.Groups[0].Id;

        ReduceResult clicked = GroupReducer.Reduce(grouped, new SwitchTabRequested(groupId, WinA));

        Assert.Contains(clicked.Commands, cmd => cmd is ActivateWindowCommand a && a.Target == WinA);
        Assert.Contains(clicked.Commands, cmd => cmd is RaiseStripCommand r && r.GroupId == groupId && r.AnchorWindow == WinA);
    }

    [Fact]
    public void WindowActivated_ForAlreadyActiveTab_RaisesStripWithoutClearingPendingOtherTab()
    {
        AppState grouped = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.Stacked),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        Guid groupId = grouped.Groups[0].Id;
        AppState pending = GroupReducer.Reduce(grouped, new SwitchTabRequested(groupId, WinB)).State;

        ReduceResult reactivated = GroupReducer.Reduce(pending, new WindowActivated(WinA));

        Assert.Equal(WinB, reactivated.State.Groups[0].PendingActiveWindow);
        Assert.Contains(reactivated.Commands, cmd => cmd is RaiseStripCommand r && r.GroupId == groupId && r.AnchorWindow == WinA);
        Assert.DoesNotContain(reactivated.Commands, cmd => cmd is WriteJournalCommand);
    }

    [Fact]
    public void InactiveModeChanged_ToMinimized_MinimizesInactiveTabs()
    {
        AppState grouped = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.Stacked),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;

        ReduceResult changed = GroupReducer.Reduce(grouped, new InactiveModeChanged(InactiveWindowMode.AlwaysMinimized));

        Assert.Equal(InactiveWindowMode.AlwaysMinimized, changed.State.InactiveMode);
        Assert.True(changed.State.Groups[0].FindMember(WinB)!.IsMinimized);
        Assert.Contains(changed.Commands, cmd => cmd is MinimizeWindowCommand m && m.Target == WinB);
    }

    [Fact]
    public void InactiveModeChanged_FromMinimizedToStacked_RestoresInactiveWithoutActivation()
    {
        AppState grouped = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.AlwaysMinimized),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;

        ReduceResult changed = GroupReducer.Reduce(grouped, new InactiveModeChanged(InactiveWindowMode.Stacked));

        Assert.Equal(InactiveWindowMode.Stacked, changed.State.InactiveMode);
        Assert.False(changed.State.Groups[0].FindMember(WinB)!.IsMinimized);
        Assert.Contains(changed.Commands, cmd => cmd is RestoreInactiveCommand r && r.Target == WinB && r.Bounds == RectA);
        Assert.DoesNotContain(changed.Commands, cmd => cmd is StackBehindCommand s && s.Inactive == WinB);
        int journalIdx = changed.Commands.ToList().FindIndex(cmd => cmd is WriteJournalCommand);
        int restoreIdx = changed.Commands.ToList().FindIndex(cmd => cmd is RestoreInactiveCommand);
        Assert.True(journalIdx >= 0 && journalIdx < restoreIdx, "Journal must be emitted before restore command.");
        WriteJournalCommand journal = (WriteJournalCommand)changed.Commands[journalIdx];
        Assert.False(journal.Groups[0].FindMember(WinB)!.IsMinimized);
    }

    [Fact]
    public void SwitchTab_ModeC_MinimizedTarget_DelegatesRestoreAndAlignToCoordinator()
    {
        AppState grouped = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.AlwaysMinimized),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        Guid groupId = grouped.Groups[0].Id;

        ReduceResult switched = GroupReducer.Reduce(grouped, new SwitchTabRequested(groupId, WinB));

        Assert.Contains(switched.Commands, cmd => cmd is ActivateWindowCommand a && a.Target == WinB);
        Assert.DoesNotContain(switched.Commands, cmd => cmd is RestoreWindowCommand r && r.Target == WinB);
        Assert.DoesNotContain(switched.Commands, cmd => cmd is MoveWindowCommand m && m.Target == WinB);
    }
}
