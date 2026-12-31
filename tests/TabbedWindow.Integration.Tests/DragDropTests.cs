using TabbedWindow.Agent;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;
using Xunit;
using static TabbedWindow.Integration.Tests.Phase2IpcAndRulesTests;

namespace TabbedWindow.Integration.Tests;

/// <summary>Drags real windows with a simulated mouse, so the tests do not move the pointer of the user.</summary>
[Collection("Desktop")]
public sealed class DragDropTests
{
    internal sealed class Rig : IDisposable
    {
        private readonly ComApartmentScope _com = new();
        private readonly DropPreviewWindow _preview;
        private readonly DragGroupingCoordinator _drag;

        public AgentHost Host { get; }
        public (int X, int Y) Cursor { get; set; }
        public bool HoldsKey { get; set; }
        public bool PressesEscape { get; set; }
        public IReadOnlyList<string> Excluded { get; set; } = ProcessExclusionMatcher.DefaultExcludedProcesses;
        public DropCue? Cue => _preview.Current;
        public nint PreviewHwnd => _preview.Hwnd;

        public Rig(string journalDir, InactiveWindowMode mode = InactiveWindowMode.AlwaysMinimized)
        {
            Host = new AgentHost(mode, BackdropTier.SolidThemed, Path.Combine(journalDir, "journal.json"));
            _preview = new DropPreviewWindow(Host.Dispatcher);
            uint pid = (uint)Environment.ProcessId;
            Func<IReadOnlyList<string>> excluded = () => Excluded;
            DropTargetFinder finder = new(pid, _preview.Hwnd, () => Host.State, () => new Dictionary<Guid, ITabStrip>(Host.Strips), excluded, null);
            DragInput input = new(() => Cursor, () => true, () => PressesEscape, _ => HoldsKey);
            _drag = new DragGroupingCoordinator(pid, _preview, finder, input, excluded, () => GroupingModifier.Ctrl, () => false,
                (anchor, incoming, index) => Host.AttachPair(anchor, incoming, activateIncoming: true, index));
        }

        public void Begin(LaunchedFixture window) => _drag.BeginDrag(window.Hwnd, WindowInspector.TryGetIdentity(window.Hwnd)!.Value);
        public bool Drop(LaunchedFixture window) => _drag.TryCompleteDrop(window.Hwnd, WindowInspector.TryGetIdentity(window.Hwnd)!.Value);

        public void Hover(int ms)
        {
            long end = Environment.TickCount64 + ms;
            do { _drag.Poll(); Thread.Sleep(8); } while (Environment.TickCount64 < end);
        }

        public void Dispose() { _preview.Dispose(); Host.Dispose(); _com.Dispose(); }
    }

    [Fact]
    public void DropOnATitleBar_ShowsTheFutureGroup_AndCreatesIt()
    {
        using LaunchedFixture below = TestProcessPaths.LaunchFixture("Drop Below", 300, 260, 700, 320);
        using LaunchedFixture dragged = TestProcessPaths.LaunchFixture("Drop Dragged", 340, 250, 500, 320);
        RunOnSta(() =>
        {
            using Rig rig = new(below.TempDir) { HoldsKey = true };
            PixelRect target = WindowInspector.TryGetExtendedFrameBounds(below.Hwnd)!.Value;
            rig.Cursor = (target.Left + 200, target.Top + 12);
            rig.Begin(dragged);
            rig.Hover(150);

            DropCue cue = Assert.IsType<DropCue>(rig.Cue);
            Assert.Equal((DropCueKind.NewGroup, "Drop Below", "Drop Dragged"), (cue.Kind, cue.FirstTabText, cue.NewTabText));
            Assert.Equal(target.Bottom, cue.Area.Bottom);
            Assert.True(cue.Strip.Bottom <= target.Top && cue.NewTab.Right <= cue.Strip.Right);
            rig.Hover(50);
            Assert.Same(cue, rig.Cue); // Nothing changed, so nothing was drawn again.

            Assert.True(rig.Drop(dragged));
            Assert.Null(rig.Cue);
            Assert.Equal([below.Hwnd, dragged.Hwnd], rig.Host.State.Groups.Single().Members.Select(m => m.Identity.Hwnd));
            PixelRect strip = WindowInspector.TryGetExtendedFrameBounds(rig.Host.Strips.Values.Single().Hwnd)!.Value;
            Assert.Equal((cue.Strip.Left, cue.Strip.Top, cue.Strip.Right), (strip.Left, strip.Top, strip.Right));
        });
    }

    [Fact]
    public void Escape_CancelsTheDrop()
    {
        using LaunchedFixture below = TestProcessPaths.LaunchFixture("Escape Below", 300, 260, 700, 320);
        using LaunchedFixture dragged = TestProcessPaths.LaunchFixture("Escape Dragged", 340, 250, 500, 320);
        RunOnSta(() =>
        {
            using Rig rig = new(below.TempDir) { HoldsKey = true };
            PixelRect target = WindowInspector.TryGetExtendedFrameBounds(below.Hwnd)!.Value;
            rig.Cursor = (target.Left + 200, target.Top + 12);
            rig.Begin(dragged);
            rig.Hover(150);
            rig.PressesEscape = true;
            rig.Hover(10);
            rig.PressesEscape = false;
            rig.Hover(150);

            Assert.Null(rig.Cue);
            Assert.False(rig.Drop(dragged));
            Assert.Empty(rig.Host.State.Groups);
        });
    }

    [Fact]
    public void Escape_AlsoCountsWhenTheMoveEndsAtTheSameMoment()
    {
        using LaunchedFixture below = TestProcessPaths.LaunchFixture("Quick Below", 300, 260, 700, 320);
        using LaunchedFixture dragged = TestProcessPaths.LaunchFixture("Quick Dragged", 340, 250, 500, 320);
        RunOnSta(() =>
        {
            using Rig rig = new(below.TempDir) { HoldsKey = true };
            PixelRect target = WindowInspector.TryGetExtendedFrameBounds(below.Hwnd)!.Value;
            rig.Cursor = (target.Left + 200, target.Top + 12);
            rig.Begin(dragged);
            rig.Hover(150);
            rig.PressesEscape = true;

            Assert.False(rig.Drop(dragged));
            Assert.Empty(rig.Host.State.Groups);
        });
    }

    [Theory]
    [InlineData(false, 100, false)] // The window only passes over the button.
    [InlineData(false, 400, true)]
    [InlineData(true, 0, true)] // The key shows the intention, so no waiting is needed.
    public void DropOnTheAddButton_AddsTheWindowAfterTheLastTab(bool holdsKey, int waitMs, bool isAdded)
    {
        using LaunchedFixture first = TestProcessPaths.LaunchFixture("Plus One", 300, 260, 900, 320);
        using LaunchedFixture second = TestProcessPaths.LaunchFixture("Plus Two", 300, 260, 900, 320);
        using LaunchedFixture dragged = TestProcessPaths.LaunchFixture("Plus Dragged", 340, 500, 500, 320);
        RunOnSta(() =>
        {
            using Rig rig = new(first.TempDir) { HoldsKey = holdsKey };
            Assert.True(rig.Host.AttachPair(first.Hwnd, second.Hwnd));
            Pump(rig.Host, null, 200);
            PixelRect button = rig.Host.Strips.Values.Single().GetAddButtonScreenRect();
            rig.Cursor = (button.Left + (button.Width / 2), button.Top + (button.Height / 2));
            rig.Begin(dragged);
            rig.Hover(waitMs);

            Assert.Equal(waitMs >= 400, rig.Cue is { Kind: DropCueKind.JoinGroup, NewTabText: "Plus Dragged" });
            Assert.Equal(isAdded, rig.Drop(dragged));
            nint[] expected = isAdded ? [first.Hwnd, second.Hwnd, dragged.Hwnd] : [first.Hwnd, second.Hwnd];
            Assert.Equal(expected, rig.Host.State.Groups.Single().Members.Select(m => m.Identity.Hwnd));
        });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // The add button needs no key, so it also explains itself without one.
    public void DraggingAnExcludedApp_SaysWhyItCannotBeGrouped(bool holdsKey)
    {
        using LaunchedFixture first = TestProcessPaths.LaunchFixture("Why One", 300, 260, 900, 320);
        using LaunchedFixture second = TestProcessPaths.LaunchFixture("Why Two", 300, 260, 900, 320);
        using LaunchedFixture dragged = TestProcessPaths.LaunchFixture("Why Dragged", 340, 500, 500, 320);
        RunOnSta(() =>
        {
            using Rig rig = new(first.TempDir) { HoldsKey = holdsKey };
            Assert.True(rig.Host.AttachPair(first.Hwnd, second.Hwnd));
            Pump(rig.Host, null, 200);
            rig.Excluded = [Path.GetFileName(TestProcessPaths.FixtureExe)];
            ITabStrip view = rig.Host.Strips.Values.Single();
            PixelRect button = view.GetAddButtonScreenRect();
            rig.Cursor = (button.Left + (button.Width / 2), button.Top + (button.Height / 2));
            rig.Begin(dragged);
            rig.Hover(400);

            Assert.Equal(DropCueKind.Refused, rig.Cue?.Kind);
            Assert.Contains("you are dragging is excluded", rig.Cue!.NewTabText);
            Assert.Equal(WindowInspector.TryGetExtendedFrameBounds(view.Hwnd), rig.Cue.Strip);
            Assert.False(rig.Drop(dragged));
            Assert.Null(rig.Cue);
            Assert.Equal(2, rig.Host.State.Groups.Single().Members.Count);
        });
    }

    [Fact]
    public void WithoutTheKey_OnlyTheAddButtonAcceptsAWindow()
    {
        using LaunchedFixture first = TestProcessPaths.LaunchFixture("Free One", 300, 260, 900, 320);
        using LaunchedFixture second = TestProcessPaths.LaunchFixture("Free Two", 300, 260, 900, 320);
        using LaunchedFixture dragged = TestProcessPaths.LaunchFixture("Free Dragged", 340, 500, 500, 320);
        RunOnSta(() =>
        {
            using Rig rig = new(first.TempDir);
            Assert.True(rig.Host.AttachPair(first.Hwnd, second.Hwnd));
            Pump(rig.Host, null, 200);
            PixelRect strip = WindowInspector.TryGetExtendedFrameBounds(rig.Host.Strips.Values.Single().Hwnd)!.Value;
            rig.Cursor = (strip.Left + 60, strip.Top + 15);
            rig.Begin(dragged);
            rig.Hover(400);

            Assert.Null(rig.Cue);
            Assert.False(rig.Drop(dragged));
        });
    }

    [Theory]
    [InlineData(InactiveWindowMode.AlwaysMinimized)]
    [InlineData(InactiveWindowMode.Stacked)] // Here the other tab lies directly under the dragged window.
    public void AGroupIsNoTargetForItsOwnWindow(InactiveWindowMode mode)
    {
        using LaunchedFixture first = TestProcessPaths.LaunchFixture("Own One", 300, 260, 900, 320);
        using LaunchedFixture second = TestProcessPaths.LaunchFixture("Own Two", 300, 260, 900, 320);
        RunOnSta(() =>
        {
            using Rig rig = new(first.TempDir, mode) { HoldsKey = true };
            Assert.True(rig.Host.AttachPair(first.Hwnd, second.Hwnd));
            Pump(rig.Host, null, 300);
            PixelRect strip = WindowInspector.TryGetExtendedFrameBounds(rig.Host.Strips.Values.Single().Hwnd)!.Value;
            foreach (int y in new[] { strip.Top + 15, strip.Bottom + 12 })
            {
                rig.Cursor = (strip.Left + 60, y);
                rig.Begin(first);
                rig.Hover(150);

                Assert.NotEqual(DropCueKind.JoinGroup, rig.Cue?.Kind);
                Assert.False(rig.Drop(first)); // The caller then ends the move of the group in the normal way.
            }
        });
    }
}
