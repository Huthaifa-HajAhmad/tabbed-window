using System.Diagnostics;
using WindowsTabber.Agent;
using WindowsTabber.Core;
using WindowsTabber.Platform;
using Xunit;

namespace WindowsTabber.Integration.Tests;

[Collection("Desktop")]
public sealed class Phase1SettingsAndEligibilityTests
{
    [Fact]
    public void SettingsStore_RoundTrips_PreservesMalformedFile_AndRejectsShiftModifier()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"wt-settings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "settings.json");
            SettingsStore store = new(path);
            AppSettings custom = AppSettings.Default with { BackdropTier = BackdropTier.BlurredWallpaper, StripGapDips = 4 };
            store.SaveAtomic(custom);

            SettingsLoadResult loaded = store.LoadOrDefault();
            Assert.Equal(BackdropTier.BlurredWallpaper, loaded.Settings.BackdropTier);
            Assert.Equal(4, loaded.Settings.StripGapDips);
            Assert.Empty(loaded.Warnings);

            const string broken = "{ invalid json";
            File.WriteAllText(path, broken);
            SettingsLoadResult fallback = store.LoadOrDefault();
            Assert.True(fallback.UsedFallbackForMalformedFile);
            Assert.Equal(InactiveWindowMode.AlwaysMinimized, fallback.Settings.InactiveMode);
            Assert.Equal(BackdropTier.SystemTransient, fallback.Settings.BackdropTier);
            Assert.Equal(broken, File.ReadAllText(path));

            File.WriteAllText(path, """{ "version": 1, "groupingModifier": "Shift", "stripGapDips": 4, "excludedProcesses": ["Shift", "notepad.exe"] }""");
            SettingsLoadResult shiftCheck = store.LoadOrDefault();
            Assert.Equal(GroupingModifier.Ctrl, shiftCheck.Settings.GroupingModifier);
            Assert.Contains("shift.exe", shiftCheck.Settings.ExcludedProcesses);
            Assert.NotEmpty(shiftCheck.Warnings);
        }
        finally
        {
            if (Directory.Exists(dir)) { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
        }
    }

    [Fact]
    public void DefaultExclusions_ExcludeRealNotepad_AndAllowOverriding()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"wt-np-{Guid.NewGuid():N}.txt");
        File.WriteAllText(tempFile, "Windows Tabber exclusion verification");
        Process? proc = null;
        try
        {
            proc = Process.Start(new ProcessStartInfo("notepad.exe", $"\"{tempFile}\"") { UseShellExecute = true });
            nint hwnd = WaitForMainWindow(proc, 5000);
            if (hwnd == 0) { return; } // Store Notepad may delegate to an existing instance.

            WindowEligibilityResult defaultResult = WindowEligibilityInspector.EvaluateEligibility(
                hwnd, (uint)Environment.ProcessId, ProcessExclusionMatcher.DefaultExcludedProcesses);
            Assert.False(defaultResult.IsEligible);
            Assert.Equal(WindowExclusionReason.ExcludedProcess, defaultResult.Reason);

            WindowEligibilityResult overrideResult = WindowEligibilityInspector.EvaluateEligibility(
                hwnd, (uint)Environment.ProcessId, []);
            Assert.True(overrideResult.IsEligible);
        }
        finally
        {
            CloseAndDispose(proc);
            if (File.Exists(tempFile)) { try { File.Delete(tempFile); } catch (IOException) { } }
        }
    }

    [Fact]
    public void RealMicrosoftEdge_TwoIsolatedWindows_AreGroupableAndGroupInModeC()
    {
        string? edgeExe = LocateEdgeExe();
        if (edgeExe is null) { return; }

        string dirA = Path.Combine(Path.GetTempPath(), $"wt-edge-a-{Guid.NewGuid():N}");
        string dirB = Path.Combine(Path.GetTempPath(), $"wt-edge-b-{Guid.NewGuid():N}");
        string journal = Path.Combine(dirA, "journal.json");
        Directory.CreateDirectory(dirA);
        Directory.CreateDirectory(dirB);
        Process? edgeA = null;
        Process? edgeB = null;
        try
        {
            edgeA = Process.Start(new ProcessStartInfo(edgeExe, $"--user-data-dir=\"{dirA}\" --no-first-run --no-default-browser-check --new-window about:blank") { UseShellExecute = false });
            edgeB = Process.Start(new ProcessStartInfo(edgeExe, $"--user-data-dir=\"{dirB}\" --no-first-run --no-default-browser-check --new-window about:blank") { UseShellExecute = false });
            nint hwndA = WaitForMainWindow(edgeA, 12000);
            nint hwndB = WaitForMainWindow(edgeB, 12000);
            Assert.True(hwndA != 0 && hwndB != 0, "Expected two isolated Microsoft Edge windows.");

            Exception? failure = null;
            Thread sta = new(() =>
            {
                try
                {
                    using ComApartmentScope com = new();
                    using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SystemTransient, journal);
                    Assert.True(host.IsGroupEligible(hwndA), "Edge window A must be eligible by default.");
                    Assert.True(host.IsGroupEligible(hwndB), "Edge window B must be eligible by default.");
                    host.AttachPair(hwndA, hwndB);
                    Pump(host, 400);
                    Assert.Single(host.State.Groups);
                    Assert.Single(host.Strips);
                    Assert.True(WindowInspector.IsWindowMinimized(hwndB), "Inactive Edge window should minimize in Mode C.");
                }
                catch (Exception ex) { failure = ex; }
            });
            sta.SetApartmentState(ApartmentState.STA);
            sta.Start();
            Assert.True(sta.Join(20000), "Edge grouping test timed out.");
            if (failure is not null) { throw new Xunit.Sdk.XunitException(failure.Message); }
        }
        finally
        {
            CloseAndDispose(edgeA);
            CloseAndDispose(edgeB);
            Thread.Sleep(300);
            if (Directory.Exists(dirA)) { try { Directory.Delete(dirA, recursive: true); } catch (IOException) { } }
            if (Directory.Exists(dirB)) { try { Directory.Delete(dirB, recursive: true); } catch (IOException) { } }
        }
    }

    private static string? LocateEdgeExe()
    {
        string[] paths =
        [
            @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
            @"C:\Program Files\Microsoft\Edge\Application\msedge.exe"
        ];
        return paths.FirstOrDefault(File.Exists);
    }

    private static nint WaitForMainWindow(Process? proc, int timeoutMs)
    {
        if (proc is null) { return 0; }
        long end = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < end && !proc.HasExited)
        {
            proc.Refresh();
            if (proc.MainWindowHandle != 0 && WindowInspector.IsWindowVisible(proc.MainWindowHandle))
            {
                return proc.MainWindowHandle;
            }
            Thread.Sleep(100);
        }
        return 0;
    }

    private static void CloseAndDispose(Process? proc)
    {
        if (proc is null) { return; }
        if (!proc.HasExited)
        {
            _ = proc.CloseMainWindow();
            if (!proc.WaitForExit(2000)) { proc.Kill(entireProcessTree: true); _ = proc.WaitForExit(2000); }
        }
        proc.Dispose();
    }

    private static void Pump(AgentHost host, int ms)
    {
        long end = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < end) { host.Tick(); Thread.Sleep(15); }
    }
}
