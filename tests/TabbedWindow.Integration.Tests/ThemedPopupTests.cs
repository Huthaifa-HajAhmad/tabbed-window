using System.Diagnostics;
using System.Runtime.InteropServices;
using TabbedWindow.Agent;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;
using Xunit;
using static TabbedWindow.Integration.Tests.Phase2IpcAndRulesTests;

namespace TabbedWindow.Integration.Tests;

/// <summary>Checks the menus and the hover preview: their colors, keyboard use and the commands that they offer.</summary>
[Collection("Desktop")]
public sealed class ThemedPopupTests
{
    private const uint WmKeyDown = 0x0100, WmChar = 0x0102;
    private const int Enter = 0x0D, Escape = 0x1B, Right = 0x27, Down = 0x28;
    private static readonly MenuEntry[] s_entries =
    [
        MenuEntry.Label("Status"), MenuEntry.Separator, new(1, "First"), new(2, "Off", IsEnabled: false), new(3, "Third"),
        new(0, "More", Children: [new(31, "Inner one"), new(32, "Inner two", IsChecked: true)]), MenuEntry.Separator, new(4, "Fourth")
    ];

    [Theory]
    [InlineData(1, WmKeyDown, new[] { Down, Down, Enter })] // The first press selects the label, as in every Windows menu.
    [InlineData(32, WmKeyDown, new[] { Down, Down, Down, Down, Down, Right, Down, Enter })]
    [InlineData(0, WmKeyDown, new[] { Down, Down, Escape })]
    [InlineData(3, WmChar, new[] { (int)'t' })] // Only one row starts with T, so it is chosen at once.
    [InlineData(0, WmChar, new[] { (int)'f', Escape })] // Two rows start with F, so the letter only selects.
    [InlineData(1, WmChar, new[] { (int)'f', Enter })]
    [InlineData(4, WmChar, new[] { (int)'f', 'F', Enter })]
    public void Menu_WorksWithTheKeyboard(int expected, uint firstMessage, int[] keys) => RunOnSta(() =>
        Assert.Equal(expected, ShowAndPress(keys, firstMessage)));

    [Fact]
    public void Menu_GivesScreenReadersTheTextOfEveryRow() => RunOnSta(() =>
    {
        IReadOnlyList<MenuEntry> entries = [new(1, "First"), new(2, "Rule R&D"), new(0, "More", Children: [new(3, "Inner")])];
        List<string> names = [];
        Task reader = Task.Run(() =>
        {
            (nint owner, nint menu) = WaitForMenu();
            try { names = UiaTestClient.ReadNames(menu); }
            finally { _ = PostMessageW(owner, WmKeyDown, Escape, 0); }
        });
        _ = ThemedMenu.Show(StripVisualOptions.Default, entries, 400, 300, returnFocusTo: 0);
        reader.GetAwaiter().GetResult();

        Assert.Equal(["First", "Rule R&D", "More"], names);
    });

    [Fact]
    public void Letter_AfterAnAmpersandInATitle_DoesNotRunTheRow() => RunOnSta(() =>
    {
        IReadOnlyList<MenuEntry> entries = [new(1, "First"), new(2, "Rule R&D")];
        Assert.Equal(0, ShowAndPress([(int)'d', Escape], WmChar, entries));
    });

    // Windows sends several messages for one click on the tray icon. The second one arrives while the menu is open.
    [Fact]
    public void TrayClick_WhileAMenuIsOpen_DoesNotOpenASecondMenu() => RunOnSta(() =>
    {
        const uint trayMessage = 0x8000 + 42;
        const int rightUp = 0x0205, contextMenu = 0x007B, select = 0x0400;
        List<int> results = [];
        using SystemTrayHost tray = new(false, () => new TrayMenuSnapshot(0, false, []), _ => { }, _ => false,
            showMenu: (_, _, _) => { results.Add(ThemedMenu.Show(StripVisualOptions.Default, s_entries, 400, 300, returnFocusTo: 0)); return null; });

        _ = PostMessageW(tray.Hwnd, trayMessage, 0, rightUp);
        _ = PostMessageW(tray.Hwnd, trayMessage, 0, select);
        Task keyboard = PressKeys([Down, Down, Enter], WmKeyDown);
        _ = SendMessageW(tray.Hwnd, trayMessage, 0, contextMenu);
        keyboard.GetAwaiter().GetResult();

        Assert.Equal([0, 1], results); // The refused menu answers first.
    });

    [Fact]
    public void Menu_LeavesNoWindowsOrDrawingObjectsBehind() => RunOnSta(() =>
    {
        using Process self = Process.GetCurrentProcess();
        _ = ShowAndPress([Escape]);
        (uint gdiBefore, uint userBefore) = WindowInspector.GetGuiResourceCounts(self.Handle);

        for (int i = 0; i < 15; i++) { _ = ShowAndPress([Escape]); }

        (uint gdiAfter, uint userAfter) = WindowInspector.GetGuiResourceCounts(self.Handle);
        Assert.True(gdiAfter <= gdiBefore + 4, $"Drawing objects: {gdiBefore} -> {gdiAfter}");
        Assert.True(userAfter <= userBefore + 4, $"Windows and menus: {userBefore} -> {userAfter}");
    });

    [Theory]
    [InlineData(0, false, false, false, new[] { TrayCommand.GroupWith, TrayCommand.SaveWorkspace, TrayCommand.UngroupAll, TrayCommand.ReopenGroup })]
    [InlineData(1, false, true, true, new TrayCommand[0])]
    [InlineData(1, true, true, true, new[] { TrayCommand.GroupWith, TrayCommand.ReopenGroup })]
    public void TrayMenu_TurnsOffWhatCannotWorkNow(int groups, bool isPaused, bool hasAppWindow, bool canReopen, TrayCommand[] expectedOff)
    {
        List<MenuEntry> entries = TrayMenu.BuildEntries(new TrayMenuSnapshot(groups, isPaused, []), hasAppWindow, canReopen);

        Assert.Equal(expectedOff, entries.Where(e => e is { Id: not 0, IsEnabled: false }).Select(e => (TrayCommand)e.Id));
        Assert.Equal(Enum.GetValues<TrayCommand>().Order(), entries.Where(e => e.Id != 0).Select(e => (TrayCommand)e.Id).Order());
    }

    [Fact]
    public void LastAppWindow_StaysTheAppWhileATaskbarOrMenuIsInFront()
    {
        using LaunchedFixture app = TestProcessPaths.LaunchFixture("Last App", 200, 200, 480, 320);
        LastAppWindow last = new();

        last.Observe(app.Hwnd, []);
        last.Observe(FindWindowW("Shell_TrayWnd", null), []);
        Assert.Equal(app.Hwnd, last.Hwnd);

        last.Observe(app.Hwnd, ["TabbedWindow.FixtureApp.exe"]); // The user is now in an app that cannot be grouped.
        Assert.Equal(0, last.Hwnd);
    }

    [Theory]
    [InlineData(ColorTheme.Classic, true)]
    [InlineData(ColorTheme.Rose, false)]
    public void HoverPreview_InTheBlendedStyle_HasTheColorsOfTheStrip(ColorTheme theme, bool isDark) => RunOnSta(() =>
    {
        TabLook look = new(theme, ColorMode.Light);
        using TabHoverPreviewWindow preview = new();
        preview.ApplyVisualOptions(StripVisualOptions.Default with { TabStyle = TabStripStyle.Blended, Look = look });

        preview.Show(new TabPreviewInfo(0, "Title", "a.exe", false, false, false, null, null, TitleBarColor: new RgbColor(20, 20, 20)), new PixelRect(200, 144, 380, 180), 96);

        Assert.Equal(isDark, preview.PanelColor.R < 128);
    });

    private static int ShowAndPress(int[] keys, uint firstMessage = WmKeyDown, IReadOnlyList<MenuEntry>? entries = null)
    {
        Task keyboard = PressKeys(keys, firstMessage);
        int chosen = ThemedMenu.Show(StripVisualOptions.Default, entries ?? s_entries, 400, 300, returnFocusTo: 0);
        keyboard.GetAwaiter().GetResult();
        return chosen;
    }

    private static Task PressKeys(int[] keys, uint firstMessage) => Task.Run(() =>
    {
        (nint owner, _) = WaitForMenu();
        for (int i = 0; i < keys.Length; i++) { Thread.Sleep(40); _ = PostMessageW(owner, i == 0 ? firstMessage : WmKeyDown, (nuint)keys[i], 0); }
    });

    private static (nint Owner, nint Menu) WaitForMenu()
    {
        nint owner = 0, menu = 0;
        Assert.True(SpinWait.SpinUntil(() => (owner = FindWindowW("TabbedWindow.MenuOwner", null)) != 0 && (menu = FindWindowW("#32768", null)) != 0, 5000), "The menu did not open.");
        return (owner, menu);
    }

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern nint FindWindowW(string? className, string? title);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool PostMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SendMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);
}
