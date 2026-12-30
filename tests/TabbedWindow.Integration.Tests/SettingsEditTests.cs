using System.Diagnostics;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Settings;
using Xunit;

namespace TabbedWindow.Integration.Tests;

/// <summary>Checks that an edit in the Settings app is never lost or replaced by an older answer.</summary>
[Collection("Desktop")]
public sealed class SettingsEditTests
{
    private static readonly AppSettings s_first = AppSettings.Default with { StripGapDips = 3 };
    private static readonly AppSettings s_second = AppSettings.Default with { StripGapDips = 9 };

    [Fact]
    public async Task EditDuringARefresh_IsNotReplacedByTheOlderAnswer()
    {
        using Phase4SettingsTests.TempFolder temp = new();
        TaskCompletionSource releaseStatus = new();
        using AgentIpcServer server = StartServer(out string pipeName, async request =>
        {
            if (request.Action == IpcActions.GetStatus) { await releaseStatus.Task; return Status(AppSettings.Default); }
            return request.Settings is { } applied ? Status(applied) : new IpcResponse(false);
        });
        SettingsController controller = CreateController(temp, pipeName);

        Task refresh = controller.RefreshAsync();
        Task edit = controller.ApplySettingsAsync(s_second);
        await Task.Delay(150);
        releaseStatus.SetResult();
        await Task.WhenAll(refresh, edit);

        Assert.Equal(s_second.StripGapDips, controller.CurrentSettings.StripGapDips);
    }

    [Fact]
    public async Task TwoQuickEdits_LeaveTheSecondOneSaved()
    {
        using Phase4SettingsTests.TempFolder temp = new();
        AppSettings? saved = null;
        using AgentIpcServer server = StartServer(out string pipeName, async request =>
        {
            if (request.Settings is not { } applied) { return new IpcResponse(false); }
            if (applied.StripGapDips == s_first.StripGapDips) { await Task.Delay(400); }
            saved = applied;
            return Status(applied);
        });
        SettingsController controller = CreateController(temp, pipeName);

        await Task.WhenAll(controller.ApplySettingsAsync(s_first), controller.ApplySettingsAsync(s_second));

        Assert.Equal(s_second.StripGapDips, saved?.StripGapDips);
        Assert.Equal(s_second.StripGapDips, controller.CurrentSettings.StripGapDips);
    }

    [Fact]
    public void ClosingSettings_RightAfterAnEdit_StillSavesIt()
    {
        using Phase4SettingsTests.TempFolder temp = new();
        SettingsStore store = new(temp.File("s.json"));
        store.SaveAtomic(AppSettings.Default);
        using Process settings = Process.Start(new ProcessStartInfo(
            TestProcessPaths.SettingsExe,
            $"--pipe-name \"wt-no-pipe-{Guid.NewGuid():N}\" --settings-path \"{store.FilePath}\" --workspaces-path \"{temp.File("w.json")}\" --page appearance")
        { UseShellExecute = false })!;
        try
        {
            Assert.True(SpinWait.SpinUntil(() => { settings.Refresh(); return settings.MainWindowHandle != 0; }, 10000), "The Settings window did not open.");
            Thread.Sleep(3000); // The page loads and learns that the app is not running.

            Assert.True(UiaTestClient.ToggleSwitch(settings.MainWindowHandle, "IconsToggle"), "The switch was not found.");
            Assert.True(settings.CloseMainWindow());

            Assert.True(settings.WaitForExit(15000), "Settings did not close.");
            Assert.False(store.LoadOrDefault().Settings.Look!.ShowIcons);
        }
        finally { if (!settings.HasExited) { settings.Kill(); _ = settings.WaitForExit(2000); } }
    }

    private static SettingsController CreateController(Phase4SettingsTests.TempFolder temp, string pipeName) =>
        new(new SettingsLaunchOptions(pipeName, temp.File("s.json"), temp.File("w.json"), "appearance", 0));

    private static AgentIpcServer StartServer(out string pipeName, Func<IpcRequest, Task<IpcResponse>> answer)
    {
        pipeName = $"wt-test-edit-{Guid.NewGuid():N}";
        return new AgentIpcServer(pipeName, (request, _) => answer(request));
    }

    private static IpcResponse Status(AppSettings settings) => new(true, Status: new AgentStatusSnapshot(1, false, 0, settings, [], []));
}
