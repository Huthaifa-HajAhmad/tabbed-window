using WindowsTabber.Core;
using Xunit;

namespace WindowsTabber.Core.Tests;

public sealed class PinnedTabAndCustomStateTests
{
    private static readonly WindowIdentity WinA = new(0x301, 3001, 10);
    private static readonly WindowIdentity WinB = new(0x302, 3002, 20);
    private static readonly WindowIdentity WinC = new(0x303, 3003, 30);
    private static readonly WindowIdentity WinD = new(0x304, 3004, 40);
    private static readonly PixelRect WorkArea = new(0, 0, 1920, 1040);
    private static readonly PixelRect RectA = new(200, 200, 1000, 800);

    private static TabMember Member(WindowIdentity id, string title) =>
        new(id, title, RectA, 96, WorkArea);

    [Fact]
    public void SetTabPinned_MovesToPinnedPrefixAndUnpinMovesToUnpinnedStart()
    {
        AppState state = CreateThreeTabGroup();
        Guid gid = state.Groups[0].Id;

        state = GroupReducer.Reduce(state, new SetTabPinnedRequested(gid, WinC, true)).State;
        Assert.Equal([WinC, WinA, WinB], state.Groups[0].Members.Select(m => m.Identity).ToArray());
        Assert.True(state.Groups[0].FindMember(WinC)!.IsPinned);

        state = GroupReducer.Reduce(state, new SetTabPinnedRequested(gid, WinB, true)).State;
        Assert.Equal([WinC, WinB, WinA], state.Groups[0].Members.Select(m => m.Identity).ToArray());

        state = GroupReducer.Reduce(state, new SetTabPinnedRequested(gid, WinC, false)).State;
        Assert.Equal([WinB, WinC, WinA], state.Groups[0].Members.Select(m => m.Identity).ToArray());
        Assert.False(state.Groups[0].FindMember(WinC)!.IsPinned);
    }

    [Fact]
    public void ReorderTab_RespectsPinnedBoundary()
    {
        AppState state = CreateThreeTabGroup();
        Guid gid = state.Groups[0].Id;
        state = GroupReducer.Reduce(state, new SetTabPinnedRequested(gid, WinA, true)).State;
        state = GroupReducer.Reduce(state, new SetTabPinnedRequested(gid, WinB, true)).State;

        // Pinned tab cannot move past pinned count (index 1).
        state = GroupReducer.Reduce(state, new ReorderTabRequested(gid, WinA, 2)).State;
        Assert.Equal([WinB, WinA, WinC], state.Groups[0].Members.Select(m => m.Identity).ToArray());

        // Unpinned tab cannot move into pinned zone (index 0).
        state = GroupReducer.Reduce(state, new ReorderTabRequested(gid, WinC, 0)).State;
        Assert.Equal([WinB, WinA, WinC], state.Groups[0].Members.Select(m => m.Identity).ToArray());
    }

    [Fact]
    public void GroupWindows_IntoExistingGroup_ClampsUnpinnedInsertIndexPastPinnedTabs()
    {
        AppState state = CreateThreeTabGroup();
        Guid gid = state.Groups[0].Id;
        state = GroupReducer.Reduce(state, new SetTabPinnedRequested(gid, WinA, true)).State;

        ReduceResult inserted = GroupReducer.Reduce(
            state,
            new GroupWindowsRequested(Member(WinA, "A"), Member(WinD, "D"), ActivateIncoming: true, InsertIndex: 0));

        Assert.Equal([WinA, WinD, WinB, WinC], inserted.State.Groups[0].Members.Select(m => m.Identity).ToArray());
    }

    [Fact]
    public void CustomTitleAndAccentColor_SetAndResetCleanly()
    {
        AppState state = CreateThreeTabGroup();
        Guid gid = state.Groups[0].Id;

        state = GroupReducer.Reduce(state, new SetTabCustomTitleRequested(gid, WinA, "  API Docs  ")).State;
        state = GroupReducer.Reduce(state, new SetTabAccentColorRequested(gid, WinA, "#2563eb")).State;

        TabMember updated = state.Groups[0].FindMember(WinA)!;
        Assert.Equal("API Docs", updated.CustomTitle);
        Assert.Equal("API Docs", updated.DisplayTitle);
        Assert.Equal("#2563EB", updated.AccentColorHex);

        state = GroupReducer.Reduce(state, new SetTabCustomTitleRequested(gid, WinA, "   ")).State;
        state = GroupReducer.Reduce(state, new SetTabAccentColorRequested(gid, WinA, null)).State;

        TabMember reset = state.Groups[0].FindMember(WinA)!;
        Assert.Null(reset.CustomTitle);
        Assert.Equal("A", reset.DisplayTitle);
        Assert.Null(reset.AccentColorHex);
    }

    [Fact]
    public void StripHeightChanged_RedocksNormalAndGroupMaximizedStrips()
    {
        AppState state = CreateThreeTabGroup();
        Guid gid = state.Groups[0].Id;

        ReduceResult compact = GroupReducer.Reduce(state, new StripHeightChanged(StripGeometry.CompactStripHeightDips));
        Assert.Equal(30, compact.State.StripHeightDips);
        Assert.Contains(compact.Commands, cmd => cmd is MoveStripCommand m && m.Bounds == new PixelRect(200, 170, 1000, 200));

        AppState maxState = GroupReducer.Reduce(compact.State, new ToggleGroupMaximizeRequested(gid, WorkArea, 96)).State;
        Assert.Equal(new PixelRect(0, 30, 1920, 1040), maxState.Groups[0].ActiveMember.Bounds);
    }

    [Fact]
    public void AutoGroupAndUndo_TagsRuleMetadataAndDetachesCleanly()
    {
        Guid ruleId = Guid.NewGuid();
        ReduceResult grouped = GroupReducer.Reduce(
            AppState.Create(),
            new AutoGroupWindowRequested(Member(WinA, "A"), Member(WinB, "B"), ruleId, "Editors"));

        TabGroup group = Assert.Single(grouped.State.Groups);
        TabMember incoming = group.FindMember(WinB)!;
        Assert.Equal(ruleId, incoming.AutoGroupedRuleId);
        Assert.Equal("Editors", incoming.AutoGroupedRuleName);

        ReduceResult undone = GroupReducer.Reduce(grouped.State, new UndoAutoGroupRequested(group.Id, WinB));
        Assert.Empty(undone.State.Groups);
        Assert.Contains(undone.Commands, cmd => cmd is RestoreWindowCommand r && r.Target == WinB);
    }

    [Fact]
    public void GroupWindows_CreateNewGroupWithPinnedIncoming_KeepsPinnedPrefix()
    {
        TabMember unpinnedTarget = Member(WinA, "Target");
        TabMember pinnedIncoming = Member(WinB, "Pinned") with { IsPinned = true };

        ReduceResult created = GroupReducer.Reduce(
            AppState.Create(),
            new GroupWindowsRequested(unpinnedTarget, pinnedIncoming, ActivateIncoming: false));

        TabGroup group = Assert.Single(created.State.Groups);
        Assert.True(group.Members[0].IsPinned);
        Assert.Equal(WinB, group.Members[0].Identity);
        Assert.False(group.Members[1].IsPinned);
    }

    private static AppState CreateThreeTabGroup()
    {
        AppState s = GroupReducer.Reduce(
            AppState.Create(),
            new GroupWindowsRequested(Member(WinA, "A"), Member(WinB, "B"))).State;
        return GroupReducer.Reduce(s, new GroupWindowsRequested(Member(WinA, "A"), Member(WinC, "C"))).State;
    }
}
