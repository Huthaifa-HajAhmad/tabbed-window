using System.Runtime.InteropServices;
using TabbedWindow.Agent;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;
using Xunit;
using static TabbedWindow.Integration.Tests.Phase2IpcAndRulesTests;

namespace TabbedWindow.Integration.Tests;

/// <summary>Checks the add button of the strip and the menu of its empty space.</summary>
[Collection("Desktop")]
public sealed class StripAddButtonTests
{
    private const uint LeftDown = 0x0201, DoubleClick = 0x0203, RightUp = 0x0205, KeyDown = 0x0100, Character = 0x0102;
    private const int Enter = 0x0D, Escape = 0x1B, Left = 120, Top = 120;

    [Theory]
    [InlineData(2, 800, 96u, false)]
    [InlineData(6, 440, 96u, true)]
    [InlineData(6, 660, 144u, true)]
    [InlineData(1, 240, 96u, false)]
    public void AddButton_StandsAfterTheTabs_AndOverlapsNothing(int tabs, int width, uint dpi, bool hasOverflow) => RunOnSta(() =>
    {
        using ComApartmentScope com = new();
        using DispatcherQueueHost dispatcher = new();
        using NativeStripWindow strip = CreateStrip(dispatcher, tabs, width, dpi);
        OverflowLayoutResult layout = strip.CurrentOverflow;
        float scale = dpi / 96f;
        float tabsEnd = (StripOverflowLayout.OuterPaddingDip * scale) + (layout.VisibleCount * layout.TabWidthPx) + ((layout.VisibleCount - 1) * StripOverflowLayout.TabGapDip * scale);
        PixelRect add = strip.GetAddButtonScreenRect();

        Assert.Equal(hasOverflow, layout.ShowOverflowButton);
        Assert.False(add.IsEmpty);
        Assert.True(add.Left - Left >= tabsEnd - 1, $"{add} covers the last tab, which ends at {tabsEnd}.");
        Assert.True(add.Right - Left <= width - 3, $"{add} leaves the strip.");
        if (hasOverflow) { Assert.True(add.Left >= strip.GetOverflowButtonScreenRect().Right); }
    });

    [Theory]
    [InlineData(800, false)] // The user turned the button off.
    [InlineData(180, true)] // There is no room for it.
    public void AddButton_CanBeAbsent(int width, bool isWanted) => RunOnSta(() =>
    {
        using ComApartmentScope com = new();
        using DispatcherQueueHost dispatcher = new();
        using NativeStripWindow strip = CreateStrip(dispatcher, tabs: 2, width);
        strip.ApplyVisualOptions(StripVisualOptions.Default with { Look = new TabLook(ShowAddButton: isWanted) });

        Assert.True(strip.GetAddButtonScreenRect().IsEmpty);
    });

    [Theory]
    [InlineData(LeftDown)]
    [InlineData(DoubleClick)] // A fast second click must not maximize the window.
    public void ClickingTheAddButton_AsksForAWindow(uint message) => RunOnSta(() =>
    {
        using ComApartmentScope com = new();
        using DispatcherQueueHost dispatcher = new();
        using NativeStripWindow strip = CreateStrip(dispatcher);
        List<GroupAction> actions = [];
        bool maximized = false;
        strip.GroupActionRequested += (action, _) => actions.Add(action);
        strip.MaximizeToggleRequested += () => maximized = true;

        PixelRect button = strip.GetAddButtonScreenRect();
        Send(strip, message, button.Left + 5 - Left, button.Top + 5 - Top);

        Assert.Equal([GroupAction.AddWindow], actions);
        Assert.False(maximized);
    });

    [Theory]
    [InlineData('a', GroupAction.AddWindow)]
    [InlineData('s', GroupAction.ShowAllTabs)]
    [InlineData('u', GroupAction.Ungroup)]
    [InlineData('c', GroupAction.OpenAppearance)]
    public void RightClickOnEmptySpace_OpensTheGroupMenu(char key, GroupAction expected) => RunOnSta(() =>
    {
        using ComApartmentScope com = new();
        using DispatcherQueueHost dispatcher = new();
        using NativeStripWindow strip = CreateStrip(dispatcher);
        List<GroupAction> actions = [];
        strip.GroupActionRequested += (action, _) => actions.Add(action);

        Task keyboard = PressInMenu(key, Enter);
        Send(strip, RightUp, 760, 15);
        keyboard.GetAwaiter().GetResult();

        Assert.Equal([expected], actions);
    });

    [Fact]
    public void ClosingTheGroupMenu_DoesNothing() => RunOnSta(() =>
    {
        using ComApartmentScope com = new();
        using DispatcherQueueHost dispatcher = new();
        using NativeStripWindow strip = CreateStrip(dispatcher);
        List<GroupAction> actions = [];
        strip.GroupActionRequested += (action, _) => actions.Add(action);
        strip.MaximizeToggleRequested += () => actions.Add(GroupAction.ToggleMaximize);

        Task keyboard = PressInMenu('s', Escape);
        Send(strip, RightUp, 760, 15);
        keyboard.GetAwaiter().GetResult();

        Assert.Empty(actions);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AddWindow_PutsTheChosenWindowIntoTheGroup_AndShowsIt(bool wasMinimized)
    {
        using LaunchedFixture first = TestProcessPaths.LaunchFixture("Add One", 200, 200, 480, 320);
        using LaunchedFixture second = TestProcessPaths.LaunchFixture("Add Two", 200, 200, 480, 320);
        using LaunchedFixture third = TestProcessPaths.LaunchFixture("Add Three", 260, 260, 480, 320);
        if (wasMinimized) { Minimize(third.Hwnd); }
        // The chosen window starts behind the group.
        TestProcessPaths.RaiseAboveOtherApps(first.Hwnd);
        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, Path.Combine(first.TempDir, "journal.json"));
            using PickerCoordinator pickers = new(host);
            host.AttachPair(first.Hwnd, second.Hwnd);
            Pump(host, null, 200);
            Guid group = host.State.Groups.Single().Id;

            pickers.ShowAddWindow(group, host.Strips[group].GetAddButtonScreenRect());
            // The list also holds the other windows of this computer. The search text leaves only one row.
            nint searchBox = FindWindowExW(FindOwnSearchPopup(), 0, "EDIT", null);
            Assert.True(SetWindowTextW(searchBox, "Add Three"));
            Assert.True(pickers.PreTranslateKey(KeyDown, Enter));
            Pump(host, null, 1200);

            Assert.Equal([first.Hwnd, second.Hwnd, third.Hwnd], host.State.Groups.Single().Members.Select(m => m.Identity.Hwnd));
            Assert.Equal(third.Hwnd, host.State.Groups.Single().ActiveWindow.Hwnd);
            Assert.False(WindowInspector.IsWindowMinimized(third.Hwnd));
            Assert.True(WindowInspector.IsWindowMinimized(first.Hwnd));
            Assert.Equal(host.State.Groups.Single().ActiveMember.Bounds, WindowInspector.TryGetExtendedFrameBounds(third.Hwnd));
        });
    }

    private static void Minimize(nint hwnd)
    {
        _ = ShowWindowAsync(hwnd, 7); // SW_SHOWMINNOACTIVE
        Assert.True(SpinWait.SpinUntil(() => WindowInspector.IsWindowMinimized(hwnd), 3000));
    }

    private static nint FindOwnSearchPopup()
    {
        nint popup = 0;
        do { popup = FindWindowExW(0, popup, "TabbedWindow.SearchPicker", null); }
        while (popup != 0 && (WindowInspector.TryGetIdentity(popup)?.Pid != Environment.ProcessId || !IsWindowVisible(popup)));
        Assert.NotEqual(0, popup);
        return popup;
    }

    private static NativeStripWindow CreateStrip(DispatcherQueueHost dispatcher, int tabs = 2, int width = 800, uint dpi = 96)
    {
        NativeStripWindow strip = new(dispatcher, new PixelRect(Left, Top, Left + width, Top + 36), dpi, BackdropTier.SolidThemed);
        strip.UpdateState(new TabStripViewModel(Guid.NewGuid(), CreateTabs(tabs), false));
        strip.SetVisible(true);
        return strip;
    }

    private static List<TabStripItem> CreateTabs(int count) =>
        [.. Enumerable.Range(0, count).Select(i => new TabStripItem(new((nint)(i + 100), 1, i + 1), $"Doc {i + 1}", i == 0))];

    private static void Send(NativeStripWindow strip, uint message, int x, int y) => _ = SendMessageW(strip.Hwnd, message, 0, (y << 16) | x);

    private static Task PressInMenu(char letter, int thenKey) => Task.Run(() =>
    {
        nint owner = 0;
        Assert.True(SpinWait.SpinUntil(() => (owner = FindWindowW("TabbedWindow.MenuOwner", null)) != 0 && FindWindowW("#32768", null) != 0, 5000), "The menu did not open.");
        Thread.Sleep(40);
        _ = PostMessageW(owner, Character, letter, 0);
        Thread.Sleep(40);
        _ = PostMessageW(owner, KeyDown, (nuint)thenKey, 0);
    });

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string? className, string? title);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern bool SetWindowTextW(nint hwnd, string text);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool ShowWindowAsync(nint hwnd, int command);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string? className, string? title);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool PostMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SendMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);
}
