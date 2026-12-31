using System.Runtime.InteropServices;
using TabbedWindow.Agent;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;
using Xunit;
using static TabbedWindow.Integration.Tests.Phase2IpcAndRulesTests;

namespace TabbedWindow.Integration.Tests;

/// <summary>Drops where one group lies above another one.</summary>
[Collection("Desktop")]
public sealed class DropOverlapTests
{
    [Fact]
    public void TheAddButtonOfACoveredStrip_DoesNotCatchAWindow()
    {
        using LaunchedFixture below1 = TestProcessPaths.LaunchFixture("Covered One", 300, 260, 600, 320);
        using LaunchedFixture below2 = TestProcessPaths.LaunchFixture("Covered Two", 300, 260, 600, 320);
        using LaunchedFixture top1 = TestProcessPaths.LaunchFixture("Upper One", 300, 260, 1200, 320);
        using LaunchedFixture top2 = TestProcessPaths.LaunchFixture("Upper Two", 300, 260, 1200, 320);
        using LaunchedFixture top3 = TestProcessPaths.LaunchFixture("Upper Three", 300, 260, 1200, 320);
        using LaunchedFixture dragged = TestProcessPaths.LaunchFixture("Upper Dragged", 340, 640, 500, 320);
        RunOnSta(() =>
        {
            using DragDropTests.Rig rig = new(below1.TempDir);
            Assert.True(rig.Host.AttachPair(below1.Hwnd, below2.Hwnd));
            Pump(rig.Host, null, 200);
            ITabStrip below = rig.Host.Strips.Values.Single();
            Assert.True(rig.Host.AttachPair(top1.Hwnd, top2.Hwnd) && rig.Host.AttachPair(top1.Hwnd, top3.Hwnd));
            Pump(rig.Host, null, 200);
            ITabStrip top = rig.Host.Strips.Values.Single(s => s != below);
            PixelRect button = below.GetAddButtonScreenRect();
            rig.Cursor = (button.Left + (button.Width / 2), button.Top + (button.Height / 2));
            // The third tab of the upper group lies above the button of the lower group.
            Assert.False(top.GetAddButtonScreenRect().Contains(rig.Cursor.X, rig.Cursor.Y));

            rig.Begin(dragged);
            rig.Hover(400);

            Assert.Null(rig.Cue);
            Assert.False(rig.Drop(dragged));
        });
    }

    [Fact]
    public void DraggingAGroupedWindow_ShowsThePreviewAboveItsOwnStrip()
    {
        using LaunchedFixture other = TestProcessPaths.LaunchFixture("Layer Target", 300, 260, 900, 320);
        using LaunchedFixture first = TestProcessPaths.LaunchFixture("Layer One", 340, 300, 700, 320);
        using LaunchedFixture second = TestProcessPaths.LaunchFixture("Layer Two", 340, 300, 700, 320);
        RunOnSta(() =>
        {
            using DragDropTests.Rig rig = new(first.TempDir) { HoldsKey = true };
            Assert.True(rig.Host.AttachPair(first.Hwnd, second.Hwnd));
            Pump(rig.Host, null, 300);
            PixelRect target = WindowInspector.TryGetExtendedFrameBounds(other.Hwnd)!.Value;
            rig.Cursor = (target.Left + 100, target.Top + 12);
            rig.Begin(first);
            rig.Hover(150);

            Assert.Equal(DropCueKind.NewGroup, rig.Cue?.Kind);
            Assert.True(IsAbove(rig.PreviewHwnd, rig.Host.Strips.Values.Single().Hwnd));
        });
    }

    [Fact]
    public void Reopen_AMaximizedGroupWhoseWindowsAreMinimized_FillsTheScreenAgain()
    {
        using LaunchedFixture first = TestProcessPaths.LaunchFixture("Big One", 300, 260, 700, 320);
        using LaunchedFixture second = TestProcessPaths.LaunchFixture("Big Two", 300, 260, 700, 320);
        RunOnSta(() =>
        {
            using DragDropTests.Rig rig = new(first.TempDir);
            AgentHost host = rig.Host;
            Assert.True(host.AttachPair(first.Hwnd, second.Hwnd));
            Pump(host, null, 300);
            ITabStrip strip = host.Strips.Values.Single();
            _ = SendMessageW(strip.Hwnd, 0x0203, 0, (14 << 16) | 60); // A double click on the first tab.
            Pump(host, null, 400);
            PixelRect full = WindowInspector.TryGetExtendedFrameBounds(first.Hwnd)!.Value;
            host.UngroupAll();
            Pump(host, null, 400);
            _ = ShowWindowAsync(first.Hwnd, 6);
            _ = ShowWindowAsync(second.Hwnd, 6);
            Pump(host, null, 400);
            Assert.True(WindowInspector.IsWindowMinimized(first.Hwnd) && WindowInspector.IsWindowMinimized(second.Hwnd));

            host.ReopenLastGroup();
            Pump(host, null, 700);

            TabGroup group = host.State.Groups.Single();
            Assert.Equal(GroupDisplayMode.GroupMaximized, group.DisplayMode);
            Assert.Equal(full, WindowInspector.TryGetExtendedFrameBounds(group.ActiveWindow.Hwnd));
        });
    }

    private static bool IsAbove(nint upper, nint lower)
    {
        for (nint next = GetWindow(upper, 2); next != 0; next = GetWindow(next, 2)) { if (next == lower) { return true; } }
        return false;
    }

    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetWindow(nint hwnd, uint cmd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SendMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool ShowWindowAsync(nint hwnd, int cmd);
}
