using System.Runtime.InteropServices;
using TabbedWindow.Agent;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;
using Xunit;
using static TabbedWindow.Integration.Tests.Phase2IpcAndRulesTests;

namespace TabbedWindow.Integration.Tests;

/// <summary>Checks "Reopen last group", "Close other tabs" and a fast double click on a close button.</summary>
[Collection("Desktop")]
public sealed class GroupCommandTests
{
    private const uint LeftUp = 0x0202, DoubleClick = 0x0203;

    [Fact]
    public void ReopenLastGroup_BringsBackTheOpenWindows()
    {
        using LaunchedFixture first = TestProcessPaths.LaunchFixture("Again One", 300, 260, 700, 320);
        using LaunchedFixture second = TestProcessPaths.LaunchFixture("Again Two", 300, 260, 700, 320);
        LaunchedFixture closed = TestProcessPaths.LaunchFixture("Again Closed", 300, 260, 700, 320);
        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using AgentHost host = CreateHost(first);
            Assert.False(host.CanReopenGroup);
            Assert.True(host.AttachPair(first.Hwnd, second.Hwnd) && host.AttachPair(first.Hwnd, closed.Hwnd));
            Pump(host, null, 300);
            host.UngroupAll();
            Pump(host, null, 500);
            Assert.True(host.CanReopenGroup);
            closed.Dispose();

            host.ReopenLastGroup();
            Pump(host, null, 800);

            TabGroup group = host.State.Groups.Single();
            Assert.Equal([first.Hwnd, second.Hwnd], group.Members.Select(m => m.Identity.Hwnd));
            Assert.Single(host.Strips);
            Assert.False(WindowInspector.IsWindowMinimized(group.ActiveWindow.Hwnd));
            Assert.False(host.CanReopenGroup);
        });
    }

    [Fact]
    public void CloseOtherTabs_KeepsTheChosenTabAndPinnedTabs()
    {
        using LaunchedFixture first = TestProcessPaths.LaunchFixture("Keep Pinned", 300, 260, 700, 320);
        using LaunchedFixture second = TestProcessPaths.LaunchFixture("Close Me", 300, 260, 700, 320);
        using LaunchedFixture third = TestProcessPaths.LaunchFixture("Keep Chosen", 300, 260, 700, 320);
        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using AgentHost host = CreateHost(first);
            Assert.True(host.AttachPair(first.Hwnd, second.Hwnd) && host.AttachPair(first.Hwnd, third.Hwnd));
            Pump(host, null, 300);
            TabGroup group = host.State.Groups.Single();
            host.SetTabPinned(group.Id, group.Members.Single(m => m.Identity.Hwnd == first.Hwnd).Identity, true);
            WindowIdentity chosen = group.Members.Single(m => m.Identity.Hwnd == third.Hwnd).Identity;

            host.HandleTabContextAction(group.Id, chosen, TabContextAction.CloseOthers, null);
            // This thread may get no window events. The regular check every five seconds then finds the closed window.
            for (int i = 0; i < 60 && host.State.Groups.Single().Members.Count > 2; i++) { Pump(host, null, 100); }

            Assert.Equal([first.Hwnd, third.Hwnd], host.State.Groups.Single().Members.Select(m => m.Identity.Hwnd));
            Assert.Equal(chosen, host.State.Groups.Single().ActiveWindow);
            Assert.False(WindowInspector.IsWindowAlive(second.Hwnd));
        });
    }

    [Fact]
    public void DoubleClickOnACloseButton_ClosesTheTab_AndDoesNotMaximize() => RunOnSta(() =>
    {
        using ComApartmentScope com = new();
        using DispatcherQueueHost dispatcher = new();
        using NativeStripWindow strip = new(dispatcher, new PixelRect(120, 120, 920, 156), 96, BackdropTier.SolidThemed);
        List<TabStripItem> tabs = [.. Enumerable.Range(1, 3).Select(i => new TabStripItem(new((nint)(i + 100), 1, i), $"Doc {i}", i == 1))];
        strip.UpdateState(new TabStripViewModel(Guid.NewGuid(), tabs, false));
        strip.SetVisible(true);
        List<WindowIdentity> closed = [];
        bool isMaximized = false;
        strip.TabCloseRequested += closed.Add;
        strip.MaximizeToggleRequested += () => isMaximized = true;

        // The close button is at the right end of the first tab.
        PixelRect slot = strip.GetDropSlotScreenRect(0);
        nint point = (18 << 16) | (int)(slot.Left - 120 + strip.CurrentOverflow.TabWidthPx - 14);
        _ = SendMessageW(strip.Hwnd, DoubleClick, 0, point);
        _ = SendMessageW(strip.Hwnd, LeftUp, 0, point);

        Assert.Equal([tabs[0].Identity], closed);
        Assert.False(isMaximized);
    });

    private static AgentHost CreateHost(LaunchedFixture first) =>
        new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, Path.Combine(first.TempDir, "journal.json"));

    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SendMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);
}
