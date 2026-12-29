using WindowsTabber.Agent;
using WindowsTabber.Core;
using WindowsTabber.Platform;
using Xunit;

namespace WindowsTabber.Integration.Tests;

[Collection("Desktop")]
public sealed class Phase2IpcAndRulesTests
{
    [Fact]
    public void NamedPipeIpc_LiveSettingsMigrationPauseAndRejectUnknownAction()
    {
        using LaunchedFixture appA = TestProcessPaths.LaunchFixture("IPC Tab A", 180, 180, 520, 340);
        using LaunchedFixture appB = TestProcessPaths.LaunchFixture("IPC Tab B", 220, 220, 520, 340);
        string dir = Path.Combine(Path.GetTempPath(), $"wt-ipc-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string settingsPath = Path.Combine(dir, "settings.json");
        string workspacesPath = Path.Combine(dir, "workspaces.json");
        string journalPath = Path.Combine(dir, "journal.json");
        string pipeName = $"wt-test-ipc-{Guid.NewGuid():N}";

        try
        {
            File.WriteAllText(settingsPath, """{ "version": 1, "inactiveMode": "AlwaysMinimized", "backdropTier": "SystemTransient", "stripGapDips": 0, "groupingModifier": "Ctrl", "excludedProcesses": ["explorer.exe", "WindowsTerminal.exe", "Notepad.exe"], "hotkeys": { "nextTab": "Win+Alt+PgDn", "previousTab": "Win+Alt+PgUp", "moveTabLeft": "Win+Alt+Shift+PgUp", "moveTabRight": "Win+Alt+Shift+PgDn", "groupWith": "Win+Alt+J", "showOverflow": "Win+Alt+O", "detachTab": "Win+Alt+U", "ungroupGroup": "" } }""");
            SettingsStore store = new(settingsPath);
            SettingsLoadResult migrated = store.LoadOrDefault();
            Assert.Equal(2, migrated.Settings.Version);
            Assert.Empty(migrated.Warnings);
            Assert.Equal("Win+Alt+Space", migrated.Settings.Hotkeys.CommandPalette);

            RunOnSta(() =>
            {
                using ComApartmentScope com = new();
                using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SystemTransient, journalPath);
                using AgentRuntimeController runtime = new(
                    host, store, migrated.Settings, migrated.Warnings,
                    enableTray: false, enableHotkeys: false, requestExit: () => { },
                    enableIpc: true, pipeName: pipeName, workspacesPath: workspacesPath);

                host.AttachPair(appA.Hwnd, appB.Hwnd);
                Pump(host, runtime, 250);

                AgentIpcClient client = new(pipeName);
                IpcResponse ping = WaitForIpc(host, runtime, () => client.SendAsync(new IpcRequest(IpcActions.Ping)));
                Assert.True(ping.Ok);
                Assert.Equal(1, ping.Status!.ActiveGroupCount);

                AppSettings updated = migrated.Settings with
                {
                    TabStyle = TabStripStyle.Compact,
                    TintOpacityPercent = 50,
                    AccentColorHex = "#2563EB",
                    StripGapDips = 4
                };
                IpcResponse applied = WaitForIpc(host, runtime, () => client.SendAsync(new IpcRequest(IpcActions.ApplySettings, Settings: updated)));
                Assert.True(applied.Ok);
                Assert.Equal(30, host.State.StripHeightDips);
                Assert.Equal(4, host.State.StripGapDips);
                Assert.Equal("#2563EB", host.CurrentVisualOptions.AccentColorHex);
                Assert.Equal(TabStripStyle.Compact, store.LoadOrDefault().Settings.TabStyle);

                PixelRect stripRect = WindowInspector.TryGetExtendedFrameBounds(host.Strips.Values.First().Hwnd)!.Value;
                uint dpi = WindowInspector.GetWindowDpi(appA.Hwnd);
                Assert.Equal(DpiScale.DipToPixels(30, dpi), stripRect.Height);

                IpcResponse paused = WaitForIpc(host, runtime, () => client.SendAsync(new IpcRequest(IpcActions.TogglePause)));
                Assert.True(paused.Ok);
                Assert.True(paused.Status!.IsPaused);

                IpcResponse bad = WaitForIpc(host, runtime, () => client.SendAsync(new IpcRequest("exec_shell")));
                Assert.False(bad.Ok);

                IpcResponse ungrouped = WaitForIpc(host, runtime, () => client.SendAsync(new IpcRequest(IpcActions.UngroupAll)));
                Assert.True(ungrouped.Ok);
                Assert.Empty(host.State.Groups);
            });
        }
        finally { CleanupDir(dir); }
    }

    [Fact]
    public void OptInAutoGrouping_OffByDefault_GroupsWhenEnabled_AndUndoDisablesWithoutRecapture()
    {
        string token = $"AutoRule-{Guid.NewGuid():N}";
        using LaunchedFixture appA = TestProcessPaths.LaunchFixture($"{token} One", 180, 180, 500, 320);
        using LaunchedFixture appB = TestProcessPaths.LaunchFixture($"{token} Two", 240, 220, 500, 320);
        string dir = Path.Combine(Path.GetTempPath(), $"wt-ag-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string settingsPath = Path.Combine(dir, "settings.json");
        string journalPath = Path.Combine(dir, "journal.json");

        try
        {
            SettingsStore store = new(settingsPath);
            Guid ruleId = Guid.NewGuid();
            AutoGroupingRule rule = new(ruleId, "Spec Docs", true, null, token);
            AppSettings offSettings = AppSettings.Default with { AutoGroupingEnabled = false, AutoGroupingRules = [rule] };
            store.SaveAtomic(offSettings);

            RunOnSta(() =>
            {
                using ComApartmentScope com = new();
                using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, journalPath,
                    autoGroupingEnabled: false, autoGroupingRules: [rule]);
                using AgentRuntimeController runtime = new(
                    host, store, offSettings, [], enableTray: false, enableHotkeys: false,
                    requestExit: () => { }, enableIpc: false);

                host.TryAutoGroupWindow(appB.Hwnd);
                Assert.Empty(host.State.Groups);

                host.ApplySettings(offSettings with { AutoGroupingEnabled = true });
                host.TryAutoGroupWindow(appB.Hwnd);
                Pump(host, runtime, 200);

                TabGroup group = Assert.Single(host.State.Groups);
                TabMember tagged = group.Members.First(m => m.AutoGroupedRuleId == ruleId);
                Assert.Equal("Spec Docs", tagged.AutoGroupedRuleName);

                host.UndoAutoGroup(group.Id, tagged.Identity, disableRule: true);
                Pump(host, runtime, 200);
                Assert.Empty(host.State.Groups);
                Assert.False(store.LoadOrDefault().Settings.AutoGroupingRules![0].Enabled);

                host.TryAutoGroupWindow(appB.Hwnd);
                Assert.Empty(host.State.Groups);
            });
        }
        finally { CleanupDir(dir); }
    }

    internal static IpcResponse WaitForIpc(AgentHost host, AgentRuntimeController runtime, Func<Task<IpcResponse>> invoke)
    {
        Task<IpcResponse> task = invoke();
        long deadline = Environment.TickCount64 + 6000;
        while (!task.IsCompleted && Environment.TickCount64 < deadline) { Pump(host, runtime, 10); }
        Assert.True(task.IsCompleted, "IPC call timed out.");
        return task.GetAwaiter().GetResult();
    }

    internal static void RunOnSta(Action action)
    {
        Exception? failure = null;
        Thread sta = new(() => { try { action(); } catch (Exception ex) { failure = ex; } });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        Assert.True(sta.Join(30000), "STA test timed out.");
        if (failure is not null) { throw new Xunit.Sdk.XunitException(failure.ToString()); }
    }

    internal static void Pump(AgentHost host, AgentRuntimeController? runtime, int ms)
    {
        long end = Environment.TickCount64 + ms;
        do
        {
            host.Tick();
            runtime?.Tick();
            Thread.Sleep(10);
        } while (Environment.TickCount64 < end);
    }

    internal static void CleanupDir(string dir)
    {
        if (Directory.Exists(dir)) { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
    }
}
