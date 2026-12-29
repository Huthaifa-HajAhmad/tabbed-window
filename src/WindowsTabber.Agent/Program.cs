using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using WindowsTabber.Core;
using WindowsTabber.Platform;
using WindowsTabber.Strip;

namespace WindowsTabber.Agent;

internal sealed record AgentReadyInfo(int Pid, IReadOnlyList<long> StripHwnds);

[JsonSerializable(typeof(AgentReadyInfo))]
internal sealed partial class AgentJsonContext : JsonSerializerContext;

internal static class Program
{
    private const uint WmQuit = 0x0012;
    private const uint PmRemove = 0x0001;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMsg { public nint Hwnd; public uint Message; public nuint WParam; public nint LParam; public uint Time; public int PtX, PtY; }

    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool PeekMessageW(out NativeMsg lpMsg, nint hWnd, uint min, uint max, uint removeMsg);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool TranslateMessage(ref NativeMsg lpMsg);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint DispatchMessageW(ref NativeMsg lpMsg);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool WaitMessage();
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nuint SetTimer(nint hWnd, nuint idEvent, uint elapseMs, nint timerFunc);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool KillTimer(nint hWnd, nuint idEvent);

    [STAThread]
    private static int Main(string[] args)
    {
        using ComApartmentScope com = new();
        AgentOptions options = AgentOptions.Parse(args);
        if (options.PrintVersion) { Console.WriteLine(AppVersionInfo.CurrentVersion); return 0; }

        SettingsStore settingsStore = new(options.SettingsPath);
        SettingsLoadResult loaded = settingsStore.LoadOrDefault();
        AppSettings effective = options.MergeWith(loaded.Settings);

        if (options.ExportDiagnostics)
        {
            string zip = AgentReleaseBridge.ExportDiagnostics(null, effective, loaded.Warnings, new DiagnosticsExportOptions(options.IncludeWindowTitles), options.DiagnosticsOutputPath);
            Console.WriteLine(zip);
            return 0;
        }
        if (options.CheckUpdates)
        {
            UpdateCheckResult check = AgentReleaseBridge.CheckForUpdatesAsync().GetAwaiter().GetResult();
            Console.WriteLine(check.Message ?? (check.UpdateAvailable ? check.LatestVersion : "Up to date."));
            return check.Succeeded ? 0 : 1;
        }

        bool useSingleInstance = !options.NoSingleInstance && !options.DemoMode && options.AttachHwnds.Count == 0 && string.IsNullOrWhiteSpace(options.PipeName);
        bool createdNew = true;
        using Mutex? instanceMutex = useSingleInstance
            ? new Mutex(initiallyOwned: true, @"Local\WindowsTabber.Agent.SingleInstance", out createdNew)
            : null;
        if (useSingleInstance && !createdNew)
        {
            Console.WriteLine("WindowsTabber.Agent is already running for this user.");
            return 0;
        }

        bool stopRequested = false;
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; stopRequested = true; };

        try
        {
            List<Process> demoChildren = [];
            DemoStageWindow? stage = null;
            StripVisualOptions visualOptions = new(
                effective.BackdropTier, effective.TabStyle, effective.TintOpacityPercent,
                effective.AccentColorHex, effective.HoverPreviewsEnabled);
            using AgentHost host = new(
                effective.InactiveMode,
                effective.BackdropTier,
                options.JournalPath,
                effective.StripGapDips,
                effective.ExcludedProcesses,
                effective.GroupingModifier,
                visualOptions: visualOptions,
                autoGroupingEnabled: effective.AutoGroupingEnabled,
                autoGroupingRules: effective.AutoGroupingRules);
            AgentReleaseBridge.RegisterCrashHandlers(() => host.State);
            using AgentRuntimeController runtime = new(
                host, settingsStore, effective, loaded.Warnings,
                enableTray: !options.NoTray && !options.DemoMode,
                enableHotkeys: !options.NoHotkeys && !options.DemoMode,
                requestExit: () => stopRequested = true,
                enableIpc: !options.DemoMode || !string.IsNullOrWhiteSpace(options.PipeName),
                pipeName: options.PipeName,
                workspacesPath: options.WorkspacesPath);

            if (options.DemoMode) { stage = StartDemoWindows(host, demoChildren, effective.InactiveMode, effective.BackdropTier); }
            else if (options.AttachHwnds.Count >= 2)
            {
                for (int i = 0; i + 1 < options.AttachHwnds.Count; i += 2) { host.AttachPair(options.AttachHwnds[i], options.AttachHwnds[i + 1]); }
            }
            else { host.RecoverFromJournal(); }

            WriteReadyFile(options.ReadyFilePath, host);
            Console.WriteLine($"WindowsTabber.Agent running (mode={effective.InactiveMode}, backdrop={effective.BackdropTier}, gap={effective.StripGapDips}DIP, groups={host.State.Groups.Count}).");

            try { RunMessageLoop(host, runtime, options.ExitAfterMs, () => stopRequested, () => stopRequested = true); }
            finally { AgentReleaseBridge.ClearActiveStateProvider(); stage?.Dispose(); StopDemoChildren(demoChildren); }
            return 0;
        }
        catch (Exception ex)
        {
            AgentReleaseBridge.HandleCrash(ex, "Program.Main");
            Console.Error.WriteLine($"WindowsTabber.Agent crashed: {ex.Message}");
            return 1;
        }
    }

    private static void RunMessageLoop(AgentHost host, AgentRuntimeController runtime, int exitAfterMs, Func<bool> isStopped, Action requestStop)
    {
        nuint timerId = SetTimer(0, 0, 8, 0);
        long startTick = Environment.TickCount64;
        try
        {
            while (!isStopped())
            {
                while (PeekMessageW(out NativeMsg msg, 0, 0, 0, PmRemove))
                {
                    if (msg.Message == WmQuit) { requestStop(); break; }
                    if (runtime.PreTranslateKey(msg.Message, msg.WParam)) { continue; }
                    TranslateMessage(ref msg);
                    DispatchMessageW(ref msg);
                }

                host.Tick();
                runtime.Tick();
                if (exitAfterMs > 0 && Environment.TickCount64 - startTick >= exitAfterMs) { break; }
                if (!isStopped()) { WaitMessage(); }
            }
        }
        finally { if (timerId != 0) { KillTimer(0, timerId); } }
    }

    private static void StopDemoChildren(List<Process> demoChildren)
    {
        foreach (Process child in demoChildren)
        {
            if (!child.HasExited) { child.CloseMainWindow(); if (!child.WaitForExit(1000)) { child.Kill(); } }
            child.Dispose();
        }
    }

    private static DemoStageWindow? StartDemoWindows(AgentHost host, List<Process> children, InactiveWindowMode initialMode, BackdropTier initialTier)
    {
        string? fixtureExe = FindFixtureExe();
        if (fixtureExe is null) { Console.WriteLine("Could not locate WindowsTabber.FixtureApp.exe; build the solution first."); return null; }

        string dir = Path.Combine(Path.GetTempPath(), $"wt-demo-{Environment.ProcessId}");
        Directory.CreateDirectory(dir);
        string readyA = Path.Combine(dir, "a.json");
        string readyB = Path.Combine(dir, "b.json");
        PixelRect narrowBounds = new(180, 155, 740, 555);
        PixelRect wideBounds = new(180, 155, 940, 635);
        Process? pA = Process.Start(new ProcessStartInfo(fixtureExe, $"--title \"Glass Terminal\" --subtitle \"ACTIVE · Mode C default (no bleed/peek)\" --x 180 --y 155 --width 560 --height 400 --translucent --alpha 170 --bg-hex 1E293B --ready-file \"{readyA}\""));
        Process? pB = Process.Start(new ProcessStartInfo(fixtureExe, $"--title \"Big Notes (INACTIVE TAB)\" --subtitle \"INACTIVE · Min size 760x480 — peeks in A/B, minimized in C\" --x 180 --y 155 --width 760 --height 480 --min-width 760 --min-height 480 --bg-hex FF8C1A --ready-file \"{readyB}\""));
        if (pA is not null) { children.Add(pA); }
        if (pB is not null) { children.Add(pB); }

        nint hwndA = WaitForFixtureHwnd(readyA);
        nint hwndB = WaitForFixtureHwnd(readyB);
        if (hwndA == 0 || hwndB == 0) { return null; }

        DemoStageWindow? stage = null;
        stage = new DemoStageWindow(
            initialMode, initialTier,
            mode => { host.ResetDemoLayout(hwndA, hwndB, narrowBounds, wideBounds, mode); stage?.UpdateSelection(mode, host.CurrentBackdropTier); },
            tier => { host.SetBackdropTier(tier); stage?.UpdateSelection(host.State.InactiveMode, tier); },
            () => host.ResetDemoLayout(hwndA, hwndB, narrowBounds, wideBounds));
        host.AttachPair(hwndA, hwndB);
        stage.PushBehind(initialMode == InactiveWindowMode.AlwaysMinimized ? hwndA : hwndB);
        return stage;
    }

    private static string? FindFixtureExe()
    {
        string nextToAgent = Path.Combine(AppContext.BaseDirectory, "WindowsTabber.FixtureApp.exe");
        if (File.Exists(nextToAgent)) { return nextToAgent; }
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        for (int i = 0; i < 6 && dir is not null; i++, dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, "tests", "WindowsTabber.FixtureApp", "bin", "Release", "net10.0-windows10.0.26100.0", "WindowsTabber.FixtureApp.exe");
            if (File.Exists(candidate)) { return candidate; }
            string debugCandidate = Path.Combine(dir.FullName, "tests", "WindowsTabber.FixtureApp", "bin", "Debug", "net10.0-windows10.0.26100.0", "WindowsTabber.FixtureApp.exe");
            if (File.Exists(debugCandidate)) { return debugCandidate; }
        }
        return null;
    }

    private static nint WaitForFixtureHwnd(string readyFile)
    {
        long deadline = Environment.TickCount64 + 5000;
        while (Environment.TickCount64 < deadline)
        {
            if (File.Exists(readyFile))
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(readyFile));
                return (nint)doc.RootElement.GetProperty("Hwnd").GetInt64();
            }
            Thread.Sleep(25);
        }
        return 0;
    }

    private static void WriteReadyFile(string? readyFile, AgentHost host)
    {
        if (string.IsNullOrWhiteSpace(readyFile)) { return; }
        string? dir = Path.GetDirectoryName(readyFile);
        if (!string.IsNullOrEmpty(dir)) { Directory.CreateDirectory(dir); }
        List<long> stripHwnds = [.. host.Strips.Values.Select(s => (long)s.Hwnd)];
        string json = JsonSerializer.Serialize(new AgentReadyInfo(Environment.ProcessId, stripHwnds), AgentJsonContext.Default.AgentReadyInfo);
        string tmp = readyFile + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, readyFile, overwrite: true);
    }
}
