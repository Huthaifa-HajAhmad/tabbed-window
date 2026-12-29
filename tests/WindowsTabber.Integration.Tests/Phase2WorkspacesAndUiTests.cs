using System.Diagnostics;
using WindowsTabber.Agent;
using WindowsTabber.Core;
using WindowsTabber.Platform;
using WindowsTabber.Strip;
using Xunit;
using static WindowsTabber.Integration.Tests.Phase2IpcAndRulesTests;

namespace WindowsTabber.Integration.Tests;

[Collection("Desktop")]
public sealed class Phase2WorkspacesAndUiTests
{
    [Fact]
    public void Workspaces_SavePreviewAndRestore_LaunchesMissingAndLeavesUnrelatedWindowUntouched()
    {
        using LaunchedFixture appA = TestProcessPaths.LaunchFixture("Workspace Doc A", 180, 180, 520, 340);
        using LaunchedFixture appB = TestProcessPaths.LaunchFixture("Workspace Doc B", 240, 220, 520, 340);
        using LaunchedFixture unrelated = TestProcessPaths.LaunchFixture("Unrelated Window", 900, 180, 420, 300);
        string dir = Path.Combine(Path.GetTempPath(), $"wt-ws-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string settingsPath = Path.Combine(dir, "settings.json");
        string workspacesPath = Path.Combine(dir, "workspaces.json");
        string journalPath = Path.Combine(dir, "journal.json");
        string pipeName = $"wt-test-ws-{Guid.NewGuid():N}";
        HashSet<int> pidsBefore = [.. Process.GetProcessesByName("WindowsTabber.FixtureApp").Select(p => p.Id)];

        try
        {
            RunOnSta(() =>
            {
                using ComApartmentScope com = new();
                SettingsStore store = new(settingsPath);
                using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, journalPath);
                using AgentRuntimeController runtime = new(
                    host, store, AppSettings.Default, [], enableTray: false, enableHotkeys: false,
                    requestExit: () => { }, enableIpc: true, pipeName: pipeName, workspacesPath: workspacesPath);

                host.AttachPair(appA.Hwnd, appB.Hwnd);
                Pump(host, runtime, 200);
                Guid gid = host.State.Groups[0].Id;
                WindowIdentity idA = host.State.Groups[0].Members[0].Identity;
                host.SetTabCustomTitle(gid, idA, "Pinned Spec");
                host.SetTabAccentColor(gid, idA, "#2563EB");
                host.SetTabPinned(gid, idA, true);

                AgentIpcClient client = new(pipeName);
                IpcResponse saved = WaitForIpc(host, runtime, () => client.SendAsync(new IpcRequest(IpcActions.SaveActiveWorkspace, TargetId: gid, Name: "Dev Review")));
                Assert.True(saved.Ok, saved.Error);
                Guid wsId = Assert.Single(saved.Workspaces!.Workspaces).Id;

                host.UngroupAll();
                appB.Process.Kill(entireProcessTree: true);
                Assert.True(appB.Process.WaitForExit(3000));
                Pump(host, runtime, 200);

                IpcResponse preview = WaitForIpc(host, runtime, () => client.SendAsync(new IpcRequest(IpcActions.PreviewWorkspaceRestore, TargetId: wsId)));
                Assert.True(preview.Ok, preview.Error);
                WorkspaceRestorePlan plan = preview.RestorePlan!;
                Assert.Equal(1, plan.Entries.Count(e => e.Status == WorkspaceRestoreEntryStatus.MatchedOpen));
                Assert.Equal(1, plan.Entries.Count(e => e.Status == WorkspaceRestoreEntryStatus.MissingLaunchable));

                int[] launchIndices = [.. plan.Entries.Where(e => e.Status == WorkspaceRestoreEntryStatus.MissingLaunchable).Select(e => e.EntryIndex)];
                IpcResponse restored = WaitForIpc(host, runtime, () => client.SendAsync(new IpcRequest(IpcActions.RestoreWorkspace, TargetId: wsId, LaunchEntryIndices: launchIndices)));
                Assert.True(restored.Ok, restored.Error);

                long deadline = Environment.TickCount64 + 8000;
                while (Environment.TickCount64 < deadline && host.State.Groups.Count == 0) { Pump(host, runtime, 80); }
                Assert.Single(host.State.Groups);
                TabMember pinned = host.State.Groups[0].Members[0];
                Assert.True(pinned.IsPinned);
                Assert.Equal("Pinned Spec", pinned.CustomTitle);
                Assert.Equal("#2563EB", pinned.AccentColorHex);
                Assert.Null(host.State.FindGroupByWindow(WindowInspector.TryGetIdentity(unrelated.Hwnd)!.Value));
                Assert.True(WindowInspector.IsWindowAlive(unrelated.Hwnd));
            });
        }
        finally
        {
            foreach (Process p in Process.GetProcessesByName("WindowsTabber.FixtureApp"))
            {
                if (!pidsBefore.Contains(p.Id)) { try { p.Kill(entireProcessTree: true); _ = p.WaitForExit(2000); } catch (InvalidOperationException) { } }
                p.Dispose();
            }
            CleanupDir(dir);
        }
    }

    [Fact]
    public void HoverPreview_OnModeCMinimizedTab_IsNonActivatingAndZeroHandleLeak()
    {
        using LaunchedFixture appA = TestProcessPaths.LaunchFixture("Preview Active", 180, 180, 500, 320);
        using LaunchedFixture appB = TestProcessPaths.LaunchFixture("Preview Minimized", 220, 200, 500, 320);
        string journal = Path.Combine(appA.TempDir, "journal.json");

        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, journal);
            host.AttachPair(appA.Hwnd, appB.Hwnd);
            Pump(host, null, 350);
            Assert.True(WindowInspector.IsWindowMinimized(appB.Hwnd));

            _ = WindowController.ActivateWindow(appA.Hwnd);
            Thread.Sleep(100);
            nint fgBefore = WindowInspector.GetForegroundHwnd();

            using TabHoverPreviewWindow preview = new();
            TabPreviewInfo validInfo = new(appB.Hwnd, "Preview Minimized", "FixtureApp.exe", true, false, false, "#2563EB", null);
            preview.Show(validInfo, new PixelRect(200, 144, 380, 180), 96);
            Assert.True(preview.IsVisible);
            Assert.True(preview.HasLiveThumbnail, "Expected DwmRegisterThumbnail to succeed on Mode C minimized window.");
            Assert.Equal(fgBefore, WindowInspector.GetForegroundHwnd());

            preview.Show(validInfo with { SourceHwnd = 0 }, new PixelRect(200, 144, 380, 180), 96);
            Assert.False(preview.HasLiveThumbnail, "Invalid source HWND must fall back cleanly to card view.");
            preview.Hide();

            using Process self = Process.GetCurrentProcess();
            (uint startGdi, uint startUser) = WindowInspector.GetGuiResourceCounts(self.Handle);
            for (int i = 0; i < 50; i++)
            {
                preview.Show(validInfo, new PixelRect(200, 144, 380, 180), 96);
                preview.Hide();
            }
            (uint endGdi, uint endUser) = WindowInspector.GetGuiResourceCounts(self.Handle);
            Assert.True(endGdi <= startGdi + 4, $"GDI leak across 50 hover preview cycles: {startGdi} -> {endGdi}");
            Assert.True(endUser <= startUser + 4, $"USER leak across 50 hover preview cycles: {startUser} -> {endUser}");
        });
    }

    [Fact]
    public void WinUi3SettingsApp_ConnectsOverPipeAndExitsCleanlyWithZeroIdleRam()
    {
        string settingsExe = LocateSettingsExe();
        string dir = Path.Combine(Path.GetTempPath(), $"wt-winui-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string settingsPath = Path.Combine(dir, "settings.json");
        string workspacesPath = Path.Combine(dir, "workspaces.json");
        string journalPath = Path.Combine(dir, "journal.json");
        string pipeName = $"wt-test-winui-{Guid.NewGuid():N}";

        try
        {
            RunOnSta(() =>
            {
                using ComApartmentScope com = new();
                SettingsStore store = new(settingsPath);
                using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SystemTransient, journalPath);
                using AgentRuntimeController runtime = new(
                    host, store, AppSettings.Default, [], enableTray: false, enableHotkeys: false,
                    requestExit: () => { }, enableIpc: true, pipeName: pipeName, workspacesPath: workspacesPath);

                using Process proc = Process.Start(new ProcessStartInfo(
                    settingsExe,
                    $"--pipe-name \"{pipeName}\" --settings-path \"{settingsPath}\" --workspaces-path \"{workspacesPath}\" --smoke-test-exit-ms 1200")
                { UseShellExecute = false }) ?? throw new InvalidOperationException("Failed to start WindowsTabber.Settings.exe.");

                long deadline = Environment.TickCount64 + 15000;
                while (!proc.HasExited && Environment.TickCount64 < deadline) { Pump(host, runtime, 40); }

                Assert.True(proc.HasExited, "WinUI 3 Settings app should exit cleanly after smoke-test timer.");
                Assert.Equal(0, proc.ExitCode);
                Assert.True(runtime.HandledIpcCount >= 1, "Expected WinUI 3 Settings app to query live agent status over named pipe.");
                long settleEnd = Environment.TickCount64 + 1500;
                while (Process.GetProcessesByName("WindowsTabber.Settings").Length > 0 && Environment.TickCount64 < settleEnd) { Thread.Sleep(50); }
                Assert.Empty(Process.GetProcessesByName("WindowsTabber.Settings"));
            });
        }
        finally { CleanupDir(dir); }
    }

    private static string LocateSettingsExe()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            string rel = Path.Combine(dir.FullName, "src", "WindowsTabber.Settings", "bin", "x64", "Release", "net10.0-windows10.0.26100.0", "win-x64", "WindowsTabber.Settings.exe");
            if (File.Exists(rel)) { return rel; }
            string dbg = Path.Combine(dir.FullName, "src", "WindowsTabber.Settings", "bin", "x64", "Debug", "net10.0-windows10.0.26100.0", "win-x64", "WindowsTabber.Settings.exe");
            if (File.Exists(dbg)) { return dbg; }
        }
        throw new FileNotFoundException("Could not locate WindowsTabber.Settings.exe. Build the solution first.");
    }
}
