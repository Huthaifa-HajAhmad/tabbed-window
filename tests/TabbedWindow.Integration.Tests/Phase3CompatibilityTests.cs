using System.Diagnostics;
using System.Runtime.InteropServices;
using TabbedWindow.Agent;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using Xunit;
using static TabbedWindow.Integration.Tests.Phase2IpcAndRulesTests;

namespace TabbedWindow.Integration.Tests;

[Collection("Desktop")]
public sealed class Phase3CompatibilityTests
{
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint FindWindowW(string? lpClassName, string? lpWindowName);

    [Fact]
    public void ElevatedCheck_FailsClosedForInvalidOrUninspectableHandles()
    {
        Assert.True(WindowInspector.IsWindowElevated(0));
        Assert.True(WindowInspector.IsWindowElevated(unchecked((nint)0xDEADBEEF)));
    }

    [Fact]
    public void ShellInfrastructureWindows_AreRefusedEvenWithEmptyExclusions()
    {
        foreach (string cls in new[] { "Progman", "Shell_TrayWnd" })
        {
            nint hwnd = FindWindowW(cls, null);
            if (hwnd == 0) { continue; }
            Assert.True(WindowEligibilityInspector.IsShellInfrastructureClass(hwnd));
            WindowEligibilityResult res = WindowEligibilityInspector.EvaluateEligibility(hwnd, (uint)Environment.ProcessId, []);
            Assert.False(res.IsEligible, $"Shell class '{cls}' must never be groupable.");
        }
    }

    [Fact]
    public void MonitorLayoutInspector_ReportsPrimaryMonitorAndMixedDpiGeometryMatches()
    {
        IReadOnlyList<MonitorLayoutInfo> monitors = MonitorLayoutInspector.GetMonitors();
        Assert.NotEmpty(monitors);
        MonitorLayoutInfo primary = Assert.Single(monitors, m => m.IsPrimary);
        Assert.True(primary.Dpi >= 96);
        Assert.True(primary.Bounds.Width > 0 && primary.Bounds.Height > 0);
        Assert.True(primary.WorkArea.Width > 0 && primary.WorkArea.Height > 0);

        foreach (uint dpi in new uint[] { 96, 120, 144, 192 })
        {
            int expectedH = DpiScale.DipToPixels(36, dpi);
            PixelRect win = new(100, 120, 900, 720);
            PixelRect strip = StripGeometry.ComputeDocked(win, primary.WorkArea, dpi, stripGapDips: 0).StripRect;
            Assert.Equal(expectedH, strip.Height);
            Assert.Equal(win.Top, strip.Bottom);
        }
    }

    [Fact]
    public void UwpCalculator_ApplicationFrameHost_GroupsAndRestoresCleanly()
    {
        using LaunchedFixture peer = TestProcessPaths.LaunchFixture("UWP Peer", 200, 200, 520, 360);
        HashSet<int> calcBefore = [.. Process.GetProcessesByName("CalculatorApp").Select(p => p.Id)];
        Process? launcher = null;
        string journal = Path.Combine(peer.TempDir, "journal.json");
        try
        {
            launcher = Process.Start(new ProcessStartInfo("calc.exe") { UseShellExecute = true });
            nint calcHwnd = WaitForWindowByProcess("ApplicationFrameHost", "Calculator", 6000);
            if (calcHwnd == 0) { return; } // Headless or missing Store Calculator skips cleanly.
            WindowEligibilityResult lastElig = WaitForEligible(calcHwnd, 3000);

            RunOnSta(() =>
            {
                using ComApartmentScope com = new();
                using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, journal);
                Assert.True(host.IsGroupEligible(calcHwnd), $"Calculator ApplicationFrameWindow ineligible: {lastElig.Reason} (proc={lastElig.ProcessName}).");
                host.AttachPair(peer.Hwnd, calcHwnd);
                Pump(host, null, 350);
                Assert.Single(host.State.Groups);
                Assert.True(WindowInspector.IsWindowMinimized(calcHwnd));

                Guid gid = host.State.Groups[0].Id;
                WindowIdentity calcId = host.State.Groups[0].Members[1].Identity;
                host.RequestSwitch(gid, calcId);
                Pump(host, null, 500);
                Assert.Equal(calcId, host.State.Groups[0].ActiveWindow);
                Assert.True(WindowInspector.IsWindowMinimized(peer.Hwnd));
            });

            Assert.True(WindowInspector.IsWindowAlive(calcHwnd));
        }
        finally
        {
            launcher?.Dispose();
            foreach (Process p in Process.GetProcessesByName("CalculatorApp"))
            {
                if (!calcBefore.Contains(p.Id)) { try { p.Kill(entireProcessTree: true); _ = p.WaitForExit(2000); } catch (InvalidOperationException) { } }
                p.Dispose();
            }
        }
    }

    [Fact]
    public void RealWinUi3SettingsWindow_GroupsAndRestoresInModeC()
    {
        using LaunchedFixture peer = TestProcessPaths.LaunchFixture("WinUI3 Peer", 160, 180, 560, 380);
        string settingsExe = LocateSettingsExe();
        string dir = Path.Combine(Path.GetTempPath(), $"wt-compat-winui-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        Process? settingsProc = null;
        try
        {
            settingsProc = Process.Start(new ProcessStartInfo(settingsExe, $"--pipe-name \"wt-no-pipe-{Guid.NewGuid():N}\" --settings-path \"{Path.Combine(dir, "s.json")}\" --workspaces-path \"{Path.Combine(dir, "w.json")}\" --smoke-test-exit-ms 5000") { UseShellExecute = false });
            nint winUiHwnd = WaitForMainWindow(settingsProc, 8000);
            Assert.True(winUiHwnd != 0, "Expected live WinUI 3 Settings HWND.");
            Thread.Sleep(1500); // A window that is still starting brings itself to the front, which would switch tabs.

            RunOnSta(() =>
            {
                using ComApartmentScope com = new();
                using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, Path.Combine(dir, "j.json"));
                Assert.True(host.IsGroupEligible(winUiHwnd));
                host.AttachPair(peer.Hwnd, winUiHwnd);
                Pump(host, null, 350);
                Assert.Single(host.State.Groups);
                Assert.True(WindowInspector.IsWindowMinimized(winUiHwnd));
            });

            if (settingsProc is not null && !settingsProc.WaitForExit(6000)) { settingsProc.Kill(entireProcessTree: true); _ = settingsProc.WaitForExit(2000); }
        }
        finally
        {
            if (settingsProc is not null) { if (!settingsProc.HasExited) { settingsProc.Kill(entireProcessTree: true); _ = settingsProc.WaitForExit(2000); } settingsProc.Dispose(); }
            CleanupDir(dir);
        }
    }

    [Fact]
    public void RealWinFormsAndWpfWindows_GroupAndSwitchInModeC()
    {
        using LaunchedFixture peer = TestProcessPaths.LaunchFixture("Framework Peer", 140, 160, 520, 340);
        string winFormsScript = "Add-Type -AssemblyName System.Windows.Forms; $f=New-Object System.Windows.Forms.Form; $f.Text='TW Compat WinForms'; $f.Width=460; $f.Height=320; $t=New-Object System.Windows.Forms.Timer; $t.Interval=5000; $t.Add_Tick({$f.Close()}); $t.Start(); [void]$f.ShowDialog()";
        string wpfScript = "Add-Type -AssemblyName PresentationFramework; $w=New-Object System.Windows.Window; $w.Title='TW Compat WPF'; $w.Width=460; $w.Height=320; $t=New-Object System.Windows.Threading.DispatcherTimer; $t.Interval=[TimeSpan]::FromSeconds(5); $t.Add_Tick({$w.Close()}); $t.Start(); [void]$w.ShowDialog()";

        foreach ((string label, string script) in new[] { ("TW Compat WinForms", winFormsScript), ("TW Compat WPF", wpfScript) })
        {
            Process? proc = null;
            try
            {
                proc = Process.Start(new ProcessStartInfo("powershell.exe", $"-NoProfile -STA -WindowStyle Hidden -Command \"{script}\"") { UseShellExecute = false, CreateNoWindow = true });
                nint hwnd = WaitForWindowTitle(label, 8000);
                Assert.True(hwnd != 0, $"Expected top-level window '{label}'.");
                RunOnSta(() =>
                {
                    using ComApartmentScope com = new();
                    using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, Path.Combine(peer.TempDir, "fw.json"));
                    Assert.True(host.IsGroupEligible(hwnd));
                    host.AttachPair(peer.Hwnd, hwnd);
                    Pump(host, null, 350);
                    Assert.Single(host.State.Groups);
                    Assert.True(WindowInspector.IsWindowMinimized(hwnd));
                });
            }
            finally
            {
                if (proc is not null) { if (!proc.HasExited) { proc.Kill(entireProcessTree: true); _ = proc.WaitForExit(2000); } proc.Dispose(); }
            }
        }
    }

    private static WindowEligibilityResult WaitForEligible(nint hwnd, int timeoutMs)
    {
        long end = Environment.TickCount64 + timeoutMs;
        WindowEligibilityResult last = default;
        while (Environment.TickCount64 < end)
        {
            last = WindowEligibilityInspector.EvaluateEligibility(hwnd, (uint)Environment.ProcessId, ProcessExclusionMatcher.DefaultExcludedProcesses);
            if (last.IsEligible) { return last; }
            Thread.Sleep(100);
        }
        return last;
    }

    private static nint WaitForWindowByProcess(string processName, string titleContains, int timeoutMs)
    {
        long end = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < end)
        {
            foreach (Process p in Process.GetProcessesByName(processName))
            {
                try
                {
                    if (p.MainWindowHandle != 0 && WindowInspector.IsWindowVisible(p.MainWindowHandle)
                        && WindowInspector.GetWindowTitle(p.MainWindowHandle).Contains(titleContains, StringComparison.OrdinalIgnoreCase))
                    {
                        return p.MainWindowHandle;
                    }
                }
                finally { p.Dispose(); }
            }
            Thread.Sleep(150);
        }
        return 0;
    }

    private static nint WaitForWindowTitle(string exactTitle, int timeoutMs)
    {
        long end = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < end)
        {
            nint hwnd = FindWindowW(null, exactTitle);
            if (hwnd != 0 && WindowInspector.IsWindowVisible(hwnd)) { return hwnd; }
            Thread.Sleep(100);
        }
        return 0;
    }

    private static nint WaitForMainWindow(Process? proc, int timeoutMs)
    {
        if (proc is null) { return 0; }
        long end = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < end && !proc.HasExited)
        {
            proc.Refresh();
            if (proc.MainWindowHandle != 0 && WindowInspector.IsWindowVisible(proc.MainWindowHandle)) { return proc.MainWindowHandle; }
            Thread.Sleep(100);
        }
        return 0;
    }

    private static string LocateSettingsExe()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            string rel = Path.Combine(dir.FullName, "src", "TabbedWindow.Settings", "bin", "x64", "Release", "net10.0-windows10.0.26100.0", "win-x64", "TabbedWindow.Settings.exe");
            if (File.Exists(rel)) { return rel; }
            string dbg = Path.Combine(dir.FullName, "src", "TabbedWindow.Settings", "bin", "x64", "Debug", "net10.0-windows10.0.26100.0", "win-x64", "TabbedWindow.Settings.exe");
            if (File.Exists(dbg)) { return dbg; }
        }
        throw new FileNotFoundException("Could not locate TabbedWindow.Settings.exe.");
    }
}
