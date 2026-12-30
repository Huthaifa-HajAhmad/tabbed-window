using System.Diagnostics;
using System.Net;
using TabbedWindow.Agent;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using Xunit;

namespace TabbedWindow.Integration.Tests;

[Collection("Desktop")]
public sealed class Phase4SettingsTests
{
    private static readonly TabLook s_customLook = new(
        ColorTheme.Forest, ColorMode.Dark, CornerRadiusDips: 3, MaxTabWidthDips: 180, TextSizeDips: 14,
        ShowIcons: false, CloseButton: CloseButtonVisibility.Always);

    [Fact]
    public void CustomLook_SurvivesTheSettingsFile()
    {
        using TempFolder temp = new();
        SettingsStore store = new(temp.File("settings.json"));

        store.SaveAtomic(AppSettings.Default with { Look = s_customLook });
        SettingsLoadResult loaded = store.LoadOrDefault();

        Assert.Empty(loaded.Warnings);
        Assert.Equal(s_customLook, loaded.Settings.Look);
        Assert.Contains("\"Forest\"", File.ReadAllText(store.FilePath));
    }

    [Fact]
    public async Task CustomLook_SurvivesTheTripBetweenSettingsAndTheRunningApp()
    {
        string pipeName = $"wt-test-look-{Guid.NewGuid():N}";
        AppSettings? received = null;
        using AgentIpcServer server = new(pipeName, (request, _) =>
        {
            received = request.Settings;
            return Task.FromResult(new IpcResponse(true));
        });

        IpcResponse reply = await new AgentIpcClient(pipeName).SendAsync(
            new IpcRequest(IpcActions.ApplySettings, Settings: AppSettings.Default with { Look = s_customLook }));

        Assert.True(reply.Ok, reply.Error);
        Assert.Equal(s_customLook, received?.Look);
    }

    [Fact]
    public void OldSettingsFileWithoutLook_GetsTheDefaultLookSilently()
    {
        using TempFolder temp = new();
        string path = temp.File("settings.json");
        File.WriteAllText(path, """{ "version": 2, "tabStyle": "Pill", "hotkeys": {} }""");

        SettingsLoadResult loaded = new SettingsStore(path).LoadOrDefault();

        Assert.Equal(new TabLook(), loaded.Settings.Look);
        Assert.DoesNotContain(loaded.Warnings, w => w.Contains("look", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false, "--no-tray")]
    [InlineData(false, "--demo")]
    public void WelcomePage_OpensOnlyOnAnEverydayLaunch(bool expected, params string[] args) =>
        Assert.Equal(expected, AgentOptions.Parse(args).IsEverydayLaunch);

    [Fact]
    public async Task UpdateCheck_WithoutAPublishedVersion_SaysSoInPlainWords()
    {
        using StubHandler notFound = new();
        using UpdateChecker checker = new(handler: notFound);

        UpdateCheckResult result = await checker.CheckAsync("1.0.0", 26100);

        Assert.False(result.UpdateAvailable);
        Assert.Contains("No published version", result.Message);
        Assert.DoesNotContain("404", result.Message);
    }

    [Theory]
    [InlineData(null, "https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/latest")]
    [InlineData("https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/tag/v2", "https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/tag/v2")]
    [InlineData("https://objects.githubusercontent.com/any-file", "https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/latest")]
    [InlineData("https://github.com/someone-else/tool/releases/tag/v2", "https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/latest")]
    [InlineData("http://github.com/Huthaifa-HajAhmad/tabbed-window/releases/tag/v2", "https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/latest")]
    [InlineData("file:///C:/Windows/notepad.exe", "https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/latest")]
    public void UpdateDownloadPage_IsTheReleasePage(string? notesUrl, string expected)
    {
        UpdateCheckResult result = new(true, true, "1.0.0", "2.0.0", null, null, notesUrl, null);

        Assert.Equal(expected, result.DownloadPageUrl);
    }

    [Theory]
    [InlineData("welcome")]
    [InlineData("appearance")]
    [InlineData("behavior")]
    [InlineData("rules")]
    public void OpeningASettingsPage_ChangesNothing(string page)
    {
        using TempFolder temp = new();
        SettingsStore store = new(temp.File("s.json"));
        store.SaveAtomic(AppSettings.Default with
        {
            Look = s_customLook, TabStyle = TabStripStyle.Pill, BackdropTier = BackdropTier.BlurredWallpaper, StripGapDips = 6,
            TintOpacityPercent = 40, AccentColorHex = "#112233", HoverPreviewsEnabled = false, GroupingModifier = GroupingModifier.Alt
        });
        string before = File.ReadAllText(store.FilePath);

        using Process settings = Process.Start(new ProcessStartInfo(
            TestProcessPaths.SettingsExe,
            $"--pipe-name \"wt-no-pipe-{Guid.NewGuid():N}\" --settings-path \"{store.FilePath}\" --workspaces-path \"{temp.File("w.json")}\" --page {page} --smoke-test-exit-ms 4000")
        { UseShellExecute = false })!;

        Assert.True(settings.WaitForExit(15000), "Settings did not close.");
        Assert.Equal(0, settings.ExitCode);
        Assert.Equal(before, File.ReadAllText(store.FilePath));
    }

    [Fact]
    public void SecondSettingsStart_ShowsItsPageInTheFirstWindow()
    {
        using TempFolder temp = new();
        string args = $"--pipe-name \"wt-no-pipe-{Guid.NewGuid():N}\" --settings-path \"{temp.File("s.json")}\" --workspaces-path \"{temp.File("w.json")}\"";
        using Process first = Process.Start(new ProcessStartInfo(TestProcessPaths.SettingsExe, args) { UseShellExecute = false })!;
        try
        {
            Assert.True(SpinWait.SpinUntil(() => { first.Refresh(); return first.MainWindowHandle != 0; }, 10000), "The Settings window did not open.");
            _ = ShowWindowAsync(first.MainWindowHandle, 7); // SW_SHOWMINNOACTIVE
            Assert.True(SpinWait.SpinUntil(() => WindowInspector.IsWindowMinimized(first.MainWindowHandle), 3000));
            using Process second = Process.Start(new ProcessStartInfo(TestProcessPaths.SettingsExe, args + " --page workspaces") { UseShellExecute = false })!;

            Assert.True(second.WaitForExit(10000), "The second Settings process did not close itself.");
            Assert.False(first.HasExited);
            Assert.True(SpinWait.SpinUntil(() => UiaTestClient.FindBounds(first.MainWindowHandle, "SaveButton") is { IsEmpty: false }, 5000), "The first window did not open the other page.");
            Assert.False(WindowInspector.IsWindowMinimized(first.MainWindowHandle));
        }
        finally
        {
            _ = first.CloseMainWindow();
            if (!first.WaitForExit(5000)) { first.Kill(); _ = first.WaitForExit(2000); }
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", ExactSpelling = true)] private static extern bool ShowWindowAsync(nint hwnd, int command);

    private sealed class StubHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    internal sealed class TempFolder : IDisposable
    {
        private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("wt-settings-test-");
        public string File(string name) => Path.Combine(_dir.FullName, name);
        public void Dispose() => _dir.Delete(recursive: true);
    }
}
