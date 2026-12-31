using TabbedWindow.Core;
using Xunit;

namespace TabbedWindow.Core.Tests;

public sealed class GroupReducerPropertyTests
{
    private static readonly PixelRect WorkArea = new(0, 0, 1920, 1040);
    private static readonly WindowIdentity[] Windows =
    [
        new(0x201, 2001, 100),
        new(0x202, 2002, 200),
        new(0x203, 2003, 300),
        new(0x204, 2004, 400),
        new(0x205, 2005, 500)
    ];

    [Theory]
    [InlineData(InactiveWindowMode.Stacked)]
    [InlineData(InactiveWindowMode.StackedMinimizeOnDrag)]
    [InlineData(InactiveWindowMode.AlwaysMinimized)]
    public void RandomEventSequences_PreserveAllGroupInvariants(InactiveWindowMode mode)
    {
        Random rng = new(42 + (int)mode);
        AppState state = AppState.Create(mode);

        for (int step = 0; step < 1000; step++)
        {
            WindowEvent next = NextRandomEvent(rng, state, step);
            state = GroupReducer.Reduce(state, next).State;
            AssertInvariants(state);
        }
    }

    private static WindowEvent NextRandomEvent(Random rng, AppState state, int step)
    {
        WindowIdentity a = Windows[rng.Next(Windows.Length)];
        WindowIdentity b = Windows[rng.Next(Windows.Length)];
        PixelRect rect = new(100 + rng.Next(400), 80 + rng.Next(200), 900 + rng.Next(300), 700 + rng.Next(200));

        return (rng.Next(27)) switch
        {
            0 => new GroupWindowsRequested(new(a, $"Win {step}", rect, 96, WorkArea), new(b, $"Win {step}B", rect, 96, WorkArea), rng.Next(2) == 0),
            1 when state.Groups.Count > 0 => new SwitchTabRequested(state.Groups[rng.Next(state.Groups.Count)].Id, a),
            2 => new WindowActivated(a),
            3 when state.Groups.Count > 0 => new TabActivationFailed(state.Groups[rng.Next(state.Groups.Count)].Id, a),
            4 => new DragStarted(a),
            5 => new DragEnded(a, rect, 96, WorkArea),
            6 => new WindowBoundsChanged(a, rect, 96, WorkArea),
            7 when state.Groups.Count > 0 => new DetachTabRequested(state.Groups[rng.Next(state.Groups.Count)].Id, a),
            8 when state.Groups.Count > 0 => new ToggleGroupMaximizeRequested(state.Groups[rng.Next(state.Groups.Count)].Id, WorkArea, 96),
            9 => new FullscreenChanged(a, rng.Next(2) == 0),
            10 => new TitleChanged(a, $"Title {step}"),
            11 => new InactiveModeChanged((InactiveWindowMode)rng.Next(3)),
            12 when state.Groups.Count > 0 => new ReorderTabRequested(state.Groups[rng.Next(state.Groups.Count)].Id, a, rng.Next(5)),
            13 => new GroupMinimized(a),
            14 => new GroupRestored(a, rect, 96, WorkArea),
            15 => new NativeMaximizeObserved(a, rect, WorkArea, 96),
            16 when state.Groups.Count > 0 => new UngroupGroupRequested(state.Groups[rng.Next(state.Groups.Count)].Id),
            17 => new WindowResponsivenessChanged(a, rng.Next(2) == 0),
            18 => new ModalStateChanged(a, rng.Next(2) == 0),
            19 when state.Groups.Count > 0 => new VirtualDesktopVisibilityChanged(state.Groups[rng.Next(state.Groups.Count)].Id, rng.Next(2) == 0),
            20 when state.Groups.Count > 0 => new SetTabPinnedRequested(state.Groups[rng.Next(state.Groups.Count)].Id, a, rng.Next(2) == 0),
            21 when state.Groups.Count > 0 => new SetTabCustomTitleRequested(state.Groups[rng.Next(state.Groups.Count)].Id, a, rng.Next(2) == 0 ? $"Custom {step}" : null),
            22 when state.Groups.Count > 0 => new SetTabAccentColorRequested(state.Groups[rng.Next(state.Groups.Count)].Id, a, rng.Next(2) == 0 ? "#2563EB" : null),
            23 => new StripHeightChanged(rng.Next(2) == 0 ? StripGeometry.CompactStripHeightDips : StripGeometry.StripHeightDips),
            24 when state.EndedGroups.Count > 0 => new ReopenGroupRequested(state.EndedGroups[^1], [.. state.EndedGroups[^1].Members.Select(m => m with { Bounds = rect, IsMinimized = rng.Next(2) == 0 })]),
            25 when state.Groups.Count > 0 => new MoveTabToGroupRequested(a, state.Groups[rng.Next(state.Groups.Count)].Id, rng.Next(2) == 0 ? null : rng.Next(4)),
            _ => new WindowDestroyed(a)
        };
    }

    private static void AssertInvariants(AppState state)
    {
        HashSet<WindowIdentity> seenWindows = [];
        HashSet<Guid> seenGroupIds = [];

        foreach (TabGroup group in state.Groups)
        {
            Assert.True(seenGroupIds.Add(group.Id), "Duplicate group ID detected.");
            Assert.True(group.Members.Count >= 2, "Group must dissolve when fewer than 2 members remain.");
            Assert.Contains(group.Members, m => m.Identity == group.ActiveWindow);
            if (!group.IsMinimizedHidden)
            {
                Assert.False(group.ActiveMember.IsMinimized, "Active tab must never remain minimized unless whole group is minimized.");
            }

            if (group.PendingActiveWindow is { } pending)
            {
                Assert.Contains(group.Members, m => m.Identity == pending);
            }

            if (group.DisplayMode == GroupDisplayMode.GroupMaximized)
            {
                Assert.NotNull(group.SavedRestoreRect);
            }
            else if (group.DisplayMode == GroupDisplayMode.Normal)
            {
                Assert.Null(group.SavedRestoreRect);
            }

            bool seenUnpinned = false;
            foreach (TabMember member in group.Members)
            {
                Assert.True(seenWindows.Add(member.Identity), "Window belongs to more than one group.");
                if (member.IsPinned)
                {
                    Assert.False(seenUnpinned, "Pinned tabs must remain in a contiguous prefix on the left.");
                }
                else
                {
                    seenUnpinned = true;
                }
            }
        }
    }
}
