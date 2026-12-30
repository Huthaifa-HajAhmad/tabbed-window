using TabbedWindow.Core;
using Xunit;

namespace TabbedWindow.Core.Tests;

public sealed class GroupReducerPhase1Tests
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
    public void GroupWindows_ActivateIncomingTrue_ActivatesDroppedWindowAndMinimizesTargetInModeC()
    {
        AppState initial = AppState.Create();
        Assert.Equal(InactiveWindowMode.AlwaysMinimized, initial.InactiveMode);

        ReduceResult result = GroupReducer.Reduce(
            initial,
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB), ActivateIncoming: true));

        TabGroup group = Assert.Single(result.State.Groups);
        Assert.Equal(WinB, group.ActiveWindow);
        Assert.False(group.ActiveMember.IsMinimized);
        Assert.True(group.FindMember(WinA)!.IsMinimized);
        Assert.Equal(RectA, group.FindMember(WinB)!.Bounds);
        Assert.Contains(result.Commands, cmd => cmd is MoveWindowCommand m && m.Target == WinB && m.Bounds == RectA);
        Assert.Contains(result.Commands, cmd => cmd is MinimizeWindowCommand m && m.Target == WinA);
        Assert.Contains(result.Commands, cmd => cmd is CreateStripCommand c && c.AnchorWindow == WinB && c.ActiveWindow == WinB);
    }

    [Fact]
    public void LastUsedGroup_FollowsTheWindowTheUserWorksWith()
    {
        WindowIdentity winD = new(0x104, 1004, 40);
        AppState state = AppState.Create();
        Assert.Null(state.FindLastUsedGroup());
        state = GroupReducer.Reduce(state, new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectA))).State;
        state = GroupReducer.Reduce(state, new GroupWindowsRequested(Member(WinC, "C", RectB), Member(winD, "D", RectB))).State;
        TabGroup first = state.FindGroupByWindow(WinA)!, second = state.FindGroupByWindow(WinC)!;
        Assert.Equal(second.Id, state.FindLastUsedGroup()!.Id);

        state = GroupReducer.Reduce(state, new WindowActivated(WinA)).State;
        Assert.Equal(first.Id, state.FindLastUsedGroup()!.Id);
        state = GroupReducer.Reduce(state, new WindowActivated(new WindowIdentity(0x999, 1, 1))).State; // A window without a group.
        Assert.Equal(first.Id, state.FindLastUsedGroup()!.Id);
        state = GroupReducer.Reduce(state, new SwitchTabRequested(second.Id, winD)).State;
        Assert.Equal(second.Id, state.FindLastUsedGroup()!.Id);
        state = GroupReducer.Reduce(state, new UngroupGroupRequested(second.Id)).State;
        Assert.Equal(first.Id, state.FindLastUsedGroup()!.Id);
    }

    [Fact]
    public void ReorderTabRequested_ReordersMembersAndEmitsJournalAndStripUpdate()
    {
        AppState state = CreateThreeTabGroup();
        Guid groupId = state.Groups[0].Id;

        ReduceResult moved = GroupReducer.Reduce(state, new ReorderTabRequested(groupId, WinC, 0));

        Assert.Equal([WinC, WinA, WinB], moved.State.Groups[0].Members.Select(m => m.Identity).ToArray());
        Assert.Contains(moved.Commands, cmd => cmd is WriteJournalCommand);
        Assert.Contains(moved.Commands, cmd => cmd is UpdateStripTabsCommand);
    }

    [Fact]
    public void RemoveActiveTab_PromotesRightNeighborOtherwiseLeftNeighbor_AndAlignsToActiveBounds()
    {
        AppState state = CreateThreeTabGroup();
        Guid groupId = state.Groups[0].Id;
        state = GroupReducer.Reduce(state, new SwitchTabRequested(groupId, WinB)).State;
        state = GroupReducer.Reduce(state, new WindowActivated(WinB)).State;

        ReduceResult removedMiddle = GroupReducer.Reduce(state, new DetachTabRequested(groupId, WinB));
        TabGroup group = Assert.Single(removedMiddle.State.Groups);
        Assert.Equal(WinC, group.ActiveWindow);
        Assert.Equal(RectA, group.ActiveMember.Bounds);
        Assert.Contains(removedMiddle.Commands, cmd => cmd is MoveWindowCommand m && m.Target == WinC && m.Bounds == RectA);

        ReduceResult removedLast = GroupReducer.Reduce(removedMiddle.State, new DetachTabRequested(groupId, WinC));
        Assert.Empty(removedLast.State.Groups);
        Assert.Contains(removedLast.Commands, cmd => cmd is RestoreWindowCommand r && r.Target == WinA);
    }

    [Fact]
    public void GroupMinimizedAndRestored_HidesStripAndRestoresSelectedMember()
    {
        AppState state = CreateThreeTabGroup();
        ReduceResult minimized = GroupReducer.Reduce(state, new GroupMinimized(WinA));

        TabGroup hiddenGroup = minimized.State.Groups[0];
        Assert.True(hiddenGroup.IsMinimizedHidden);
        Assert.True(hiddenGroup.ShouldHideStrip);
        Assert.Contains(minimized.Commands, cmd => cmd is HideStripCommand);

        ReduceResult restored = GroupReducer.Reduce(minimized.State, new GroupRestored(WinB, RectB, 96, WorkArea));
        TabGroup shownGroup = restored.State.Groups[0];
        Assert.False(shownGroup.IsMinimizedHidden);
        Assert.False(shownGroup.ShouldHideStrip);
        Assert.Equal(WinB, shownGroup.ActiveWindow);
        Assert.False(shownGroup.FindMember(WinB)!.IsMinimized);
        Assert.True(shownGroup.FindMember(WinA)!.IsMinimized);
        Assert.Contains(restored.Commands, cmd => cmd is ShowStripCommand s && s.AnchorWindow == WinB);
        Assert.Contains(restored.Commands, cmd => cmd is MoveStripCommand m && m.AnchorWindow == WinB);
    }

    [Fact]
    public void NativeMaximizeObserved_EntersGroupMaximizedAndPreservesNormalBounds()
    {
        AppState state = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.AlwaysMinimized),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;

        ReduceResult maximized = GroupReducer.Reduce(state, new NativeMaximizeObserved(WinA, RectA, WorkArea, 96));

        TabGroup group = maximized.State.Groups[0];
        Assert.Equal(GroupDisplayMode.GroupMaximized, group.DisplayMode);
        Assert.Equal(RectA, group.SavedRestoreRect);
        Assert.Contains(maximized.Commands, cmd => cmd is RestoreForGroupMaximizeCommand r && r.Target == WinA && r.NormalBounds == RectA && r.MaximizedBounds == new PixelRect(0, 36, 1920, 1040));
        Assert.Contains(maximized.Commands, cmd => cmd is MoveStripCommand m && m.Bounds == new PixelRect(0, 0, 1920, 36));
    }

    [Fact]
    public void ModalStateChanged_BlocksSwitchAndDetach_WithFeedbackCommand()
    {
        AppState state = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.AlwaysMinimized),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        Guid groupId = state.Groups[0].Id;

        state = GroupReducer.Reduce(state, new ModalStateChanged(WinA, true)).State;
        Assert.True(state.Groups[0].IsModalBlocked);

        ReduceResult blockedSwitch = GroupReducer.Reduce(state, new SwitchTabRequested(groupId, WinB));
        Assert.Equal(WinA, blockedSwitch.State.Groups[0].ActiveWindow);
        Assert.Contains(blockedSwitch.Commands, cmd => cmd is ModalBlockedFeedbackCommand f && f.GroupId == groupId && f.ActiveWindow == WinA);
        Assert.DoesNotContain(blockedSwitch.Commands, cmd => cmd is ActivateWindowCommand);

        ReduceResult blockedDetach = GroupReducer.Reduce(state, new DetachTabRequested(groupId, WinA));
        Assert.Single(blockedDetach.State.Groups);
        Assert.Contains(blockedDetach.Commands, cmd => cmd is ModalBlockedFeedbackCommand);

        AppState cleared = GroupReducer.Reduce(state, new ModalStateChanged(WinA, false)).State;
        Assert.False(cleared.Groups[0].IsModalBlocked);
    }

    [Fact]
    public void VirtualDesktopVisibilityChanged_HidesAndShowsStripWithoutDroppingMembership()
    {
        AppState state = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.AlwaysMinimized),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        Guid groupId = state.Groups[0].Id;

        ReduceResult hidden = GroupReducer.Reduce(state, new VirtualDesktopVisibilityChanged(groupId, false));
        Assert.Single(hidden.State.Groups);
        Assert.True(hidden.State.Groups[0].IsDesktopHidden);
        Assert.True(hidden.State.Groups[0].ShouldHideStrip);
        Assert.Contains(hidden.Commands, cmd => cmd is HideStripCommand);

        ReduceResult shown = GroupReducer.Reduce(hidden.State, new VirtualDesktopVisibilityChanged(groupId, true));
        Assert.False(shown.State.Groups[0].IsDesktopHidden);
        Assert.Contains(shown.Commands, cmd => cmd is ShowStripCommand);
    }

    [Fact]
    public void WindowResponsivenessChanged_UpdatesFlagAndStrip()
    {
        AppState state = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.AlwaysMinimized),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;

        ReduceResult hung = GroupReducer.Reduce(state, new WindowResponsivenessChanged(WinB, true));
        Assert.True(hung.State.Groups[0].FindMember(WinB)!.IsUnresponsive);
        Assert.Contains(hung.Commands, cmd => cmd is UpdateStripTabsCommand);
    }

    [Fact]
    public void StripGapChanged_UpdatesStripPlacementWithGap()
    {
        AppState state = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.AlwaysMinimized, stripGapDips: 0),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;

        ReduceResult gapped = GroupReducer.Reduce(state, new StripGapChanged(4));

        Assert.Equal(4, gapped.State.StripGapDips);
        Assert.Contains(gapped.Commands, cmd => cmd is MoveStripCommand m && m.Bounds == new PixelRect(200, 160, 1000, 196));
    }

    [Fact]
    public void UngroupAllRequested_DissolvesAllGroupsAndRestoresWindows()
    {
        WindowIdentity winD = new(0x104, 1004, 40);
        AppState state = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.AlwaysMinimized),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        state = GroupReducer.Reduce(state, new GroupWindowsRequested(Member(WinC, "C", RectA), Member(winD, "D", RectB))).State;

        ReduceResult result = GroupReducer.Reduce(state, new UngroupAllRequested());

        Assert.Empty(result.State.Groups);
        Assert.Equal(2, result.Commands.Count(cmd => cmd is DestroyStripCommand));
        Assert.Contains(result.Commands, cmd => cmd is RestoreWindowCommand r && r.Target == WinB);
        Assert.Contains(result.Commands, cmd => cmd is RestoreWindowCommand r && r.Target == winD);
    }

    [Fact]
    public void RecoverGroupRequested_PreservesExactOrderAndRestoreRect()
    {
        Guid groupId = Guid.NewGuid();
        PixelRect saved = new(120, 140, 920, 740);
        TabMember[] members = [Member(WinC, "C", RectA), Member(WinA, "A", RectA), Member(WinB, "B", RectA)];

        ReduceResult recovered = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.AlwaysMinimized),
            new RecoverGroupRequested(groupId, members, WinA, IsGroupMaximized: true, saved));

        TabGroup group = Assert.Single(recovered.State.Groups);
        Assert.Equal(groupId, group.Id);
        Assert.Equal([WinC, WinA, WinB], group.Members.Select(m => m.Identity).ToArray());
        Assert.Equal(WinA, group.ActiveWindow);
        Assert.Equal(GroupDisplayMode.GroupMaximized, group.DisplayMode);
        Assert.Equal(saved, group.SavedRestoreRect);
        Assert.Contains(recovered.Commands, cmd => cmd is CreateStripCommand c && c.GroupId == groupId && c.AnchorWindow == WinA);
    }

    [Fact]
    public void GroupWindows_IntoExistingGroupWithInsertIndex_InsertsAtRequestedSlot()
    {
        WindowIdentity winD = new(0x104, 1004, 40);
        AppState state = CreateThreeTabGroup();

        ReduceResult inserted = GroupReducer.Reduce(
            state,
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(winD, "D", RectB), ActivateIncoming: true, InsertIndex: 1));

        TabGroup group = Assert.Single(inserted.State.Groups);
        Assert.Equal([WinA, winD, WinB, WinC], group.Members.Select(m => m.Identity).ToArray());
        Assert.Equal(winD, group.ActiveWindow);
    }

    [Fact]
    public void BoundsChanged_Within4PxToleranceWhileGroupMaximized_PreservesGroupMaximizedAndRestoreRect()
    {
        AppState state = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.AlwaysMinimized),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        Guid groupId = state.Groups[0].Id;
        state = GroupReducer.Reduce(state, new ToggleGroupMaximizeRequested(groupId, WorkArea, 96)).State;
        PixelRect maxBounds = state.Groups[0].ActiveMember.Bounds;

        PixelRect jittered = new(maxBounds.Left + 2, maxBounds.Top + 1, maxBounds.Right - 2, maxBounds.Bottom - 2);
        ReduceResult afterJitter = GroupReducer.Reduce(state, new WindowBoundsChanged(WinA, jittered, 96, WorkArea));
        Assert.Equal(GroupDisplayMode.GroupMaximized, afterJitter.State.Groups[0].DisplayMode);
        Assert.Equal(RectA, afterJitter.State.Groups[0].SavedRestoreRect);

        PixelRect dragged = new(120, 120, 920, 720);
        ReduceResult afterDrag = GroupReducer.Reduce(afterJitter.State, new WindowBoundsChanged(WinA, dragged, 96, WorkArea));
        Assert.Equal(GroupDisplayMode.Normal, afterDrag.State.Groups[0].DisplayMode);
        Assert.Null(afterDrag.State.Groups[0].SavedRestoreRect);
    }

    private static AppState CreateThreeTabGroup()
    {
        AppState state = GroupReducer.Reduce(
            AppState.Create(InactiveWindowMode.AlwaysMinimized),
            new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinB, "B", RectB))).State;
        return GroupReducer.Reduce(state, new GroupWindowsRequested(Member(WinA, "A", RectA), Member(WinC, "C", RectA))).State;
    }
}
