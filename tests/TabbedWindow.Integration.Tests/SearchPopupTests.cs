using TabbedWindow.Agent;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;
using Xunit;
using static TabbedWindow.Integration.Tests.Phase2IpcAndRulesTests;

namespace TabbedWindow.Integration.Tests;

/// <summary>Checks the search popup: its keyboard use and the rows of the command palette.</summary>
[Collection("Desktop")]
public sealed class SearchPopupTests
{
    private const uint WmKeyDown = 0x0100;
    private const int Tab = 0x09, Enter = 0x0D, Escape = 0x1B, End = 0x23, Home = 0x24, Up = 0x26, Down = 0x28;

    [Theory]
    [InlineData("one", new[] { Enter })]
    [InlineData("three", new[] { Down, Down, Enter })]
    [InlineData("two", new[] { Down, Down, Up, Enter })]
    [InlineData("three", new[] { Down, Down, Down, Down, Enter })]
    [InlineData("three", new[] { Tab, End, Enter })]
    [InlineData("one", new[] { Tab, End, Home, Enter })]
    [InlineData(null, new[] { Down, Escape })]
    public void Keyboard_MovesThroughTheRowsAndChoosesOne(string? expected, int[] keys) => RunOnSta(() =>
    {
        string? chosen = null;
        using SearchablePickerWindow picker = new();
        List<PickerItem> rows = [new("one", "one", ""), new("two", "two", ""), new("three", "three", "")];
        picker.Show(new PixelRect(300, 200, 800, 240), 96, "Search", rows, 0, _ => false, item => { chosen = item.Id; return true; });

        foreach (int key in keys) { Assert.True(picker.PreTranslateKey(WmKeyDown, (nuint)key)); }

        Assert.Equal(expected, chosen);
        Assert.False(picker.IsOpen);
    });

    [Fact]
    public void Palette_WithoutAGroup_OffersOnlyWhatWorksNow() => RunOnSta(() =>
    {
        using TempJournal journal = new();
        using ComApartmentScope com = new();
        using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, journal.Path);
        List<string> opened = [];
        WorkspaceDefinition workspace = new(Guid.NewGuid(), "Monday", 0, false, null, [new("a.exe", null, null, null, null, false)]);

        PaletteMenuModel model = Build(host, opened, null, new WorkspaceDocument(1, [workspace]));

        Assert.Equal(["Workspaces", "Commands"], model.Items.Select(i => i.Section).Distinct());
        Assert.DoesNotContain(model.Items, i => i.Id == "global:ungroup-all");
        Assert.Contains(model.Items, i => i.Title == "Open \"Monday\"…" && i.Subtitle == "1 tab");
        Assert.Equal(model.Items.Select(i => i.Id).Order(), model.Actions.Keys.Order());
        model.Actions[$"ws:{workspace.Id:N}"]();
        model.Actions["global:theme"]();
        Assert.Equal(["workspaces", "appearance"], opened);
    });

    [Fact]
    public void Palette_WithAGroup_ListsItsTabsFirstAndSwitchesToThem()
    {
        using LaunchedFixture first = TestProcessPaths.LaunchFixture("Palette One", 200, 200, 480, 320);
        using LaunchedFixture second = TestProcessPaths.LaunchFixture("Palette Two", 200, 200, 480, 320);
        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, Path.Combine(first.TempDir, "journal.json"));
            host.AttachPair(first.Hwnd, second.Hwnd);
            Pump(host, null, 200);
            TabGroup group = host.State.Groups.Single();
            TabMember other = group.Members.Single(m => m.Identity != group.ActiveWindow);

            PaletteMenuModel model = Build(host, [], group, WorkspaceDocument.Empty);

            Assert.Equal(["Open tabs", "This tab", "Commands"], model.Items.Select(i => i.Section).Distinct());
            Assert.Equal(["Palette One", "Palette Two"], model.Items.Take(2).Select(i => i.Title).Order());
            Assert.Equal(group.ActiveMember.DisplayTitle, model.Items.Single(i => i.IsHighlighted).Title);
            model.Actions["act:pin"]();
            Assert.True(host.State.Groups.Single().FindMember(group.ActiveWindow)!.IsPinned);
            model.Actions[$"tab:{other.Identity.Hwnd}"]();
            Pump(host, null, 900);
            Assert.Equal(other.Identity, host.State.Groups.Single().ActiveWindow);
        });
    }

    private static PaletteMenuModel Build(AgentHost host, List<string> openedPages, TabGroup? group, WorkspaceDocument workspaces) =>
        new CommandPaletteBuilder(host, HotkeyConfig.Default, new PaletteActions(
            () => { }, (_, _) => { }, _ => { }, page => openedPages.Add(page ?? ""), () => { }, () => { })).Build(group, workspaces);

    private sealed class TempJournal : IDisposable
    {
        private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("wt-palette-test-");
        public string Path => System.IO.Path.Combine(_dir.FullName, "journal.json");
        public void Dispose() => _dir.Delete(recursive: true);
    }
}
