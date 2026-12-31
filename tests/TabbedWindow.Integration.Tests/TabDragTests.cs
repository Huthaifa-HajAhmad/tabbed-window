using System.Runtime.InteropServices;
using TabbedWindow.Agent;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;
using Xunit;
using static TabbedWindow.Integration.Tests.Phase2IpcAndRulesTests;

namespace TabbedWindow.Integration.Tests;

/// <summary>Drags a tab with mouse messages that go only to the strip, so the pointer of the user stays where it is.</summary>
[Collection("Desktop")]
public sealed class TabDragTests
{
    private const uint MouseMove = 0x0200, LeftDown = 0x0201, LeftUp = 0x0202;

    [Theory]
    [InlineData(200, 640, false)] // The other strip is below.
    [InlineData(820, 200, false)] // Side by side. The mouse leaves the strip without moving up or down.
    [InlineData(200, 640, true)] // Paused: the tab becomes a window of its own, as before.
    public void DroppingATabOnAnotherStrip_MovesItThere(int otherX, int otherY, bool isPaused)
    {
        using LaunchedFixture a1 = TestProcessPaths.LaunchFixture("Move A1", 200, 200, 560, 260);
        using LaunchedFixture a2 = TestProcessPaths.LaunchFixture("Move A2", 200, 200, 560, 260);
        using LaunchedFixture a3 = TestProcessPaths.LaunchFixture("Move A3", 200, 200, 560, 260);
        using LaunchedFixture b1 = TestProcessPaths.LaunchFixture("Move B1", otherX, otherY, 560, 260);
        using LaunchedFixture b2 = TestProcessPaths.LaunchFixture("Move B2", otherX, otherY, 560, 260);
        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, Path.Combine(a1.TempDir, "journal.json"));
            Assert.True(host.AttachPair(a1.Hwnd, a2.Hwnd) && host.AttachPair(a1.Hwnd, a3.Hwnd) && host.AttachPair(b1.Hwnd, b2.Hwnd));
            Pump(host, null, 500);
            Guid targetId = host.State.Groups.Single(g => g.Members[0].Identity.Hwnd == b1.Hwnd).Id;
            ITabStrip source = host.Strips.Single(s => s.Key != targetId).Value;
            ITabStrip target = host.Strips[targetId];
            WindowIdentity moved = WindowInspector.TryGetIdentity(a2.Hwnd)!.Value; // This one is in the background.
            Assert.True(WindowInspector.IsWindowMinimized(a2.Hwnd));
            host.SetPaused(isPaused);

            PixelRect from = source.GetDropSlotScreenRect(1);
            PixelRect firstTab = target.GetDropSlotScreenRect(0), secondTab = target.GetDropSlotScreenRect(1);
            (int X, int Y) start = (from.Left + 40, from.Top + 12), end = (secondTab.Left + 5, firstTab.Top + 12);
            Send(source, LeftDown, start);
            Send(source, MouseMove, (start.X + 60, start.Y));
            Assert.Null(host.DropPreview.Current); // Still above its own strip: this only changes the order.
            Send(source, MouseMove, end);
            bool isShown = host.DropPreview.Current is { Kind: DropCueKind.JoinGroup, NewTabText: "Move A2" };
            Assert.True(isShown != isPaused, $"Preview: {host.DropPreview.Current}. At the mouse: '{GetTitleAt(end)}', strip at {firstTab}, mouse at {end}.");
            Send(source, MouseMove, start);
            Assert.Null(host.DropPreview.Current);
            Send(source, MouseMove, end);
            Send(source, LeftUp, end);
            Pump(host, null, 300);

            Assert.Null(host.DropPreview.Current);
            nint[] expected = isPaused ? [b1.Hwnd, b2.Hwnd] : [b1.Hwnd, a2.Hwnd, b2.Hwnd];
            Assert.Equal(expected, host.State.FindGroupById(targetId)!.Members.Select(m => m.Identity.Hwnd));
            Assert.Equal([a1.Hwnd, a3.Hwnd], host.State.Groups.Single(g => g.Id != targetId).Members.Select(m => m.Identity.Hwnd));
            Assert.False(WindowInspector.IsWindowMinimized(a2.Hwnd));
            if (isPaused) { return; }
            // Windows can refuse to bring the window to the front, because the test sends no real mouse input. The tab then stays the chosen one for a short time.
            TabGroup joined = host.State.FindGroupById(targetId)!;
            Assert.Equal(moved, joined.PendingActiveWindow ?? joined.ActiveWindow);
            PixelRect strip = WindowInspector.TryGetExtendedFrameBounds(target.Hwnd)!.Value;
            Assert.True(SpinWait.SpinUntil(() => IsBelow(strip, a2.Hwnd), 300), $"Strip at {strip}, window at {WindowInspector.TryGetWindowRect(a2.Hwnd)}, minimized: {WindowInspector.IsWindowMinimized(a2.Hwnd)}.");
        });
    }

    // The drawn frame can still be the one of the minimized window for a moment, so this reads the real position, which includes the invisible border.
    private static bool IsBelow(PixelRect strip, nint hwnd) =>
        WindowInspector.TryGetWindowRect(hwnd) is { } window && Math.Abs(window.Left - strip.Left) <= 12 && Math.Abs(window.Top - strip.Bottom) <= 12;

    private static string GetTitleAt((int X, int Y) point) => WindowInspector.GetWindowTitle(GetAncestor(WindowFromPoint(((long)point.Y << 32) | (uint)point.X), 2));

    private static void Send(ITabStrip strip, uint message, (int X, int Y) screen)
    {
        PixelRect bounds = WindowInspector.TryGetExtendedFrameBounds(strip.Hwnd)!.Value;
        _ = SendMessageW(strip.Hwnd, message, 0, ((screen.Y - bounds.Top) << 16) | ((screen.X - bounds.Left) & 0xFFFF));
    }

    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint WindowFromPoint(long point);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SendMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);
}
