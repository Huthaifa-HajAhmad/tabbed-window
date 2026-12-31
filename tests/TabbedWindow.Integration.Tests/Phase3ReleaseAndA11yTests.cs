using System.Diagnostics;
using System.IO.Compression;
using Microsoft.Win32;
using TabbedWindow.Agent;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;
using Xunit;
using static TabbedWindow.Integration.Tests.Phase2IpcAndRulesTests;

namespace TabbedWindow.Integration.Tests;

[Collection("Desktop")]
public sealed class Phase3ReleaseAndA11yTests
{
    [Fact]
    public void UiaOverflowAudit_ExposesAutomationIdsAndInvokesOverflowButton()
    {
        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using DispatcherQueueHost dispatcher = new();
            using NativeStripWindow strip = new(dispatcher, new PixelRect(120, 120, 440, 156), 96, BackdropTier.SolidThemed);
            bool overflowTriggered = false;
            strip.GroupActionRequested += (action, _) => overflowTriggered = action == GroupAction.ShowAllTabs;

            List<TabStripItem> items = [];
            for (int i = 0; i < 6; i++)
            {
                items.Add(new TabStripItem(new((nint)(i + 100), 1, i + 1), $"Doc {i + 1}", i == 0));
            }

            strip.UpdateState(new TabStripViewModel(Guid.NewGuid(), items, false));
            strip.SetVisible(true);
            Assert.True(strip.CurrentOverflow.ShowOverflowButton);

            UiaStripAudit audit = default!;
            Exception? error = null;
            Thread mta = new(() =>
            {
                try { audit = UiaTestClient.AuditStrip(strip.Hwnd, invokeOverflow: true); }
                catch (Exception ex) { error = ex; }
            });
            mta.SetApartmentState(ApartmentState.MTA);
            mta.Start();
            Assert.True(mta.Join(5000));
            Assert.Null(error);
            Assert.Equal("TabbedWindowStripRoot", audit.RootAutomationId);
            Assert.True(audit.OverflowButtonInvoked, "Expected TabStripOverflowButton to expose IInvokeProvider.");
            Assert.True(overflowTriggered, "Invoking UIA overflow button must ask for all tabs.");
        });
    }

    [Fact]
    public void StartupRegistration_IsolatedKey_TogglesAndCleansUp()
    {
        string subKey = $@"Software\TabbedWindowTest\Run-{Guid.NewGuid():N}";
        StartupRegistration reg = new(subKey, "TabbedWindow");
        try
        {
            Assert.False(reg.IsEnabled());
            reg.SetEnabled(true, TestProcessPaths.AgentExe);
            Assert.True(reg.IsEnabled());
            Assert.Equal($"\"{Path.GetFullPath(TestProcessPaths.AgentExe)}\" --startup", reg.GetCommandLine());
            reg.SetEnabled(false);
            Assert.False(reg.IsEnabled());
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\TabbedWindowTest", throwOnMissingSubKey: false);
        }
    }

    [Fact]
    public void AuthenticodeVerifier_FailsClosedOnUnsignedOrTampered_AndAcceptsSignedSystemBinary()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"wt-sign-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            string fakeExe = Path.Combine(dir, "unsigned.exe");
            File.WriteAllText(fakeExe, "MZ-not-signed");
            string realHash = AuthenticodeVerifier.ComputeSha256Hex(fakeExe);

            AuthenticodeVerifier verifier = new();
            Assert.False(verifier.VerifyFile(fakeExe, realHash).IsValid);
            Assert.False(verifier.VerifyFile(fakeExe, new string('0', 64)).IsValid);

            string kernel32 = Path.Combine(Environment.SystemDirectory, "kernel32.dll");
            string kHash = AuthenticodeVerifier.ComputeSha256Hex(kernel32);
            PayloadVerificationResult ok = verifier.VerifyFile(kernel32, kHash);
            Assert.True(ok.IsValid, ok.Error);
            Assert.False(string.IsNullOrWhiteSpace(ok.SignerSubject));
            Assert.Contains("Microsoft", ok.SignerSubject, StringComparison.OrdinalIgnoreCase);
        }
        finally { CleanupDir(dir); }
    }

    [Fact]
    public async Task StagedUpdateApplier_RollsBackWhenPostSwapHealthCheckFails()
    {
        string root = Path.Combine(Path.GetTempPath(), $"wt-upd-{Guid.NewGuid():N}");
        string installDir = Path.Combine(root, "install");
        string stagedDir = Path.Combine(root, "staged");
        string backupDir = Path.Combine(root, "backup");
        Directory.CreateDirectory(installDir);
        Directory.CreateDirectory(stagedDir);
        try
        {
            File.WriteAllText(Path.Combine(installDir, StagedUpdateApplier.AgentExecutableName), "v1-good");
            File.WriteAllText(Path.Combine(stagedDir, StagedUpdateApplier.AgentExecutableName), "v2-bad");

            int calls = 0;
            StagedUpdateResult result = await StagedUpdateApplier.ApplyStagedDirectoryAsync(
                installDir, stagedDir, backupDir,
                (_, _) => { calls++; return Task.FromResult(calls == 1); }); // Pre-swap passes, post-swap fails.

            Assert.False(result.Succeeded);
            Assert.True(result.RolledBack);
            Assert.Equal("v1-good", File.ReadAllText(Path.Combine(installDir, StagedUpdateApplier.AgentExecutableName)));

            // Also confirm rollback when post-swap probe throws instead of returning false.
            Directory.CreateDirectory(stagedDir);
            File.WriteAllText(Path.Combine(stagedDir, StagedUpdateApplier.AgentExecutableName), "v3-throws");
            int throwCalls = 0;
            StagedUpdateResult throwRes = await StagedUpdateApplier.ApplyStagedDirectoryAsync(
                installDir, stagedDir, backupDir,
                (_, _) => { throwCalls++; if (throwCalls == 2) { throw new InvalidOperationException("probe boom"); } return Task.FromResult(true); });
            Assert.False(throwRes.Succeeded);
            Assert.True(throwRes.RolledBack);
            Assert.Equal("v1-good", File.ReadAllText(Path.Combine(installDir, StagedUpdateApplier.AgentExecutableName)));
        }
        finally { CleanupDir(root); }
    }

    [Fact]
    public async Task UpdateChecker_BlocksUnallowedRedirect_AndStripsUtf8Bom()
    {
        int calls = 0;
        using RedirectStubHandler redirectHandler = new(() =>
        {
            calls++;
            HttpResponseMessage resp = new(System.Net.HttpStatusCode.Found);
            resp.Headers.Location = new Uri("https://evil.example.com/payload.json");
            return resp;
        });
        using (UpdateChecker checker = new("https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/latest/download/update-manifest.json", handler: redirectHandler))
        {
            UpdateCheckResult res = await checker.CheckAsync("1.0.0", 28000);
            Assert.False(res.Succeeded);
            Assert.Equal(1, calls);
        }

        const string validJson = """{"schemaVersion":1,"version":"1.1.0","publishedAtUtc":"2026-12-30T00:00:00Z","installerUrl":"https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/download/v1.1.0/setup.exe","installerSha256":"0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef","minimumOsBuild":22000}""";
        byte[] bomBytes = [0xEF, 0xBB, 0xBF, .. System.Text.Encoding.UTF8.GetBytes(validJson)];
        using RedirectStubHandler bomHandler = new(() => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(bomBytes) });
        using UpdateChecker bomChecker = new("https://github.com/Huthaifa-HajAhmad/tabbed-window/releases/latest/download/update-manifest.json", handler: bomHandler);
        UpdateCheckResult bomRes = await bomChecker.CheckAsync("1.0.0", 28000);
        Assert.True(bomRes.Succeeded, bomRes.Message);
        Assert.True(bomRes.UpdateAvailable);
        Assert.Equal("1.1.0", bomRes.LatestVersion);
    }

    private sealed class RedirectStubHandler(Func<HttpResponseMessage> factory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(factory());
    }

    [Fact]
    public void DiagnosticsBundleExporter_AndCrashLogStore_RedactTitlesAndPathsByDefault()
    {
        string root = Path.Combine(Path.GetTempPath(), $"wt-diag-{Guid.NewGuid():N}");
        string logsDir = Path.Combine(root, "logs");
        string fakeProfile = @"C:\Users\SecretPerson";
        Directory.CreateDirectory(root);
        try
        {
            CrashLogStore logs = new(logsDir, maxFiles: 2);
            for (int i = 0; i < 4; i++)
            {
                _ = logs.WriteCrashLog(new InvalidOperationException($@"Boom at {fakeProfile}\doc{i}.txt"), "Test", fakeProfile);
            }
            Assert.Equal(2, Directory.GetFiles(logsDir, "crash-*.log").Length);

            DiagnosticsSummary summary = new(
                DateTimeOffset.UtcNow, "1.0.0", Environment.OSVersion.VersionString, Environment.OSVersion.Version.Build,
                Environment.ProcessorCount, false, false, false, MonitorLayoutInspector.GetMonitors(),
                [$@"Warn {fakeProfile}\file.json"], logs.TryGetLatestSummary());
            DiagnosticsGroupEntry grp = new(Guid.NewGuid(), GroupDisplayMode.Normal,
                [new DiagnosticsTabEntry(10, "msedge.exe", "Confidential Payroll", true, false, false, null, null)]);

            string redactedZip = DiagnosticsBundleExporter.Export(
                summary, AppSettings.Default, [grp], null, logs,
                new DiagnosticsExportOptions(IncludeWindowTitles: false),
                Path.Combine(root, "redacted.zip"), fakeProfile);

            using (ZipArchive zip = ZipFile.OpenRead(redactedZip))
            {
                string groupsJson = ReadEntry(zip, "groups-summary.json");
                string summaryJson = ReadEntry(zip, "summary.json");
                string crashes = ReadEntry(zip, "recent-crashes.txt");
                Assert.DoesNotContain("Confidential Payroll", groupsJson);
                Assert.Contains("[redacted]", groupsJson);
                Assert.DoesNotContain("SecretPerson", summaryJson, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("SecretPerson", crashes, StringComparison.OrdinalIgnoreCase);
            }

            string optInZip = DiagnosticsBundleExporter.Export(
                summary, AppSettings.Default, [grp], null, logs,
                new DiagnosticsExportOptions(IncludeWindowTitles: true),
                Path.Combine(root, "optin.zip"), fakeProfile);
            using (ZipArchive zip = ZipFile.OpenRead(optInZip))
            {
                Assert.Contains("Confidential Payroll", ReadEntry(zip, "groups-summary.json"));
            }
        }
        finally { CleanupDir(root); }
    }

    [Fact]
    public void IpcPhase3Actions_HealthCheckAndDiagnostics_WorkOnLiveAgent()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"wt-ipc3-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string pipeName = $"wt-test-p3-{Guid.NewGuid():N}";
        try
        {
            RunOnSta(() =>
            {
                using ComApartmentScope com = new();
                SettingsStore store = new(Path.Combine(dir, "settings.json"));
                using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, Path.Combine(dir, "journal.json"));
                using AgentRuntimeController runtime = new(
                    host, store, AppSettings.Default, [], enableTray: false, enableHotkeys: false,
                    requestExit: () => { }, enableIpc: true, pipeName: pipeName, workspacesPath: Path.Combine(dir, "ws.json"));

                AgentIpcClient client = new(pipeName);
                IpcResponse health = WaitForIpc(host, runtime, () => client.SendAsync(new IpcRequest(IpcActions.HealthCheck)));
                Assert.True(health.Ok, health.Error);
                Assert.Equal(AppVersionInfo.CurrentVersion, health.Status?.AppVersion);

                IpcResponse diag = WaitForIpc(host, runtime, () => client.SendAsync(new IpcRequest(IpcActions.ExportDiagnostics, Flag: false)));
                Assert.True(diag.Ok, diag.Error);
                Assert.True(!string.IsNullOrWhiteSpace(diag.DiagnosticsZipPath) && File.Exists(diag.DiagnosticsZipPath));
                if (File.Exists(diag.DiagnosticsZipPath)) { try { File.Delete(diag.DiagnosticsZipPath); } catch (IOException) { } }
            });
        }
        finally { CleanupDir(dir); }
    }

    [Theory]
    [InlineData("welcome")]
    [InlineData("appearance")]
    [InlineData("behavior")]
    [InlineData("rules")]
    [InlineData("workspaces")]
    [InlineData("status")]
    public void WinUi3SettingsPages_OpenAndExitCleanly(string page)
    {
        string? settingsExe = null;
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            string rel = Path.Combine(dir.FullName, "src", "TabbedWindow.Settings", "bin", "x64", "Release", "net10.0-windows10.0.26100.0", "win-x64", "TabbedWindow.Settings.exe");
            if (File.Exists(rel)) { settingsExe = rel; break; }
            string dbg = Path.Combine(dir.FullName, "src", "TabbedWindow.Settings", "bin", "x64", "Debug", "net10.0-windows10.0.26100.0", "win-x64", "TabbedWindow.Settings.exe");
            if (File.Exists(dbg)) { settingsExe = dbg; break; }
        }
        Assert.NotNull(settingsExe);

        string temp = Path.Combine(Path.GetTempPath(), $"wt-page-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            using Process proc = Process.Start(new ProcessStartInfo(
                settingsExe!,
                $"--pipe-name \"wt-offline-{Guid.NewGuid():N}\" --settings-path \"{Path.Combine(temp, "s.json")}\" --workspaces-path \"{Path.Combine(temp, "w.json")}\" --page {page} --smoke-test-exit-ms 700")
            { UseShellExecute = false }) ?? throw new InvalidOperationException("Failed to start Settings.");
            Assert.True(proc.WaitForExit(15000));
            Assert.Equal(0, proc.ExitCode);
            long settle = Environment.TickCount64 + 1500;
            while (Process.GetProcessesByName("TabbedWindow.Settings").Length > 0 && Environment.TickCount64 < settle) { Thread.Sleep(50); }
            Assert.Empty(Process.GetProcessesByName("TabbedWindow.Settings"));
        }
        finally { CleanupDir(temp); }
    }

    private static string ReadEntry(ZipArchive zip, string name)
    {
        ZipArchiveEntry entry = zip.GetEntry(name) ?? throw new InvalidOperationException($"Missing entry '{name}'.");
        using StreamReader reader = new(entry.Open());
        return reader.ReadToEnd();
    }
}
