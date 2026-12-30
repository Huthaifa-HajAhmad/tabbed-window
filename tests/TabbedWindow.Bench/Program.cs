using System.Diagnostics;
using System.Text.Json;
using TabbedWindow.Core;
using TabbedWindow.Platform;

namespace TabbedWindow.Bench;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--drag-only"))
        {
            for (int i = 0; i < 6; i++) { Console.WriteLine(BenchStressProbes.RunDragProbe(i % 2 == 0 ? 60 : 120)); }
            return 0;
        }

        Console.WriteLine("Running Tabbed Window Phase 0 benchmarks and probes...");

        List<ModeBenchResult> modes =
        [
            BenchProbes.RunModeProbe(InactiveWindowMode.Stacked),
            BenchProbes.RunModeProbe(InactiveWindowMode.StackedMinimizeOnDrag),
            BenchProbes.RunModeProbe(InactiveWindowMode.AlwaysMinimized)
        ];

        ResourceBenchResult res3 = BenchProbes.RunResourceProbe(3);
        ResourceBenchResult res4 = BenchProbes.RunResourceProbe(4);
        ResourceBenchResult res5 = BenchProbes.RunResourceProbe(5);
        double marginal = Math.Round((res5.PrivateMemoryMb - res3.PrivateMemoryMb) / 2.0, 2);

        List<DragLagResult> drag = [BenchStressProbes.RunDragProbe(60), BenchStressProbes.RunDragProbe(120)];
        LeakBenchResult leaks = BenchStressProbes.RunLeakProbe();
        List<BackdropProbeResult> backdrops = BenchStressProbes.RunBackdropProbe();
        AotProbeResult aot = RunAotProbe();

        Phase0BenchReport report = new(
            DateTime.UtcNow,
            Environment.OSVersion.VersionString,
            Environment.ProcessorCount,
            modes,
            [res3, res4, res5],
            marginal,
            drag,
            leaks,
            backdrops,
            aot);

        string logDir = Path.Combine(BenchProbes.RepoRoot, "artifacts", "logs");
        Directory.CreateDirectory(logDir);
        string reportPath = Path.Combine(logDir, "phase0-bench.json");
        File.WriteAllText(reportPath, JsonSerializer.Serialize(report, BenchJsonContext.Default.Phase0BenchReport));

        PrintSummary(report, reportPath);
        return 0;
    }

    private static AotProbeResult RunAotProbe()
    {
        string logDir = Path.Combine(BenchProbes.RepoRoot, "artifacts", "logs");
        Directory.CreateDirectory(logDir);
        string outDir = Path.Combine(BenchProbes.RepoRoot, "artifacts", "aot-publish");
        string logPath = Path.Combine(logDir, "aot-publish.log");
        string proj = Path.Combine(BenchProbes.RepoRoot, "src", "TabbedWindow.Agent", "TabbedWindow.Agent.csproj");

        ProcessStartInfo psi = new("dotnet", $"publish \"{proj}\" -c Release -r win-x64 -p:PublishAot=true -o \"{outDir}\" --nologo")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };

        string vsInstaller = @"C:\Program Files (x86)\Microsoft Visual Studio\Installer";
        if (Directory.Exists(vsInstaller))
        {
            psi.Environment["PATH"] = vsInstaller + Path.PathSeparator + (psi.Environment["PATH"] ?? string.Empty);
        }

        using Process proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start dotnet publish.");
        string stdout = proc.StandardOutput.ReadToEnd();
        string stderr = proc.StandardError.ReadToEnd();
        proc.WaitForExit();
        File.WriteAllText(logPath, stdout + Environment.NewLine + stderr);

        string exePath = Path.Combine(outDir, "TabbedWindow.Agent.exe");
        double? sizeMb = proc.ExitCode == 0 && File.Exists(exePath)
            ? Math.Round(new FileInfo(exePath).Length / (1024.0 * 1024.0), 2)
            : null;
        string summary = proc.ExitCode == 0
            ? SmokeTestAotBinary(exePath, sizeMb)
            : ExtractFirstError(stdout + Environment.NewLine + stderr);
        return new AotProbeResult(proc.ExitCode == 0, proc.ExitCode, sizeMb, summary);
    }

    private static string SmokeTestAotBinary(string exePath, double? sizeMb)
    {
        var a = BenchProbes.LaunchFixture("AOT Smoke A", 140, 160, 460, 300);
        var b = BenchProbes.LaunchFixture("AOT Smoke B", 220, 200, 460, 300);
        string dir = Path.Combine(Path.GetTempPath(), $"wt-aot-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string readyPath = Path.Combine(dir, "ready.json");
        string journalPath = Path.Combine(dir, "journal.json");
        string pipeName = $"wt-aot-pipe-{Guid.NewGuid():N}";

        try
        {
            string args = $"--inactive-mode A --backdrop 1 --no-tray --no-hotkeys --pipe-name \"{pipeName}\" --attach-hwnds {a.Hwnd},{b.Hwnd} --journal-path \"{journalPath}\" --ready-file \"{readyPath}\" --exit-after-ms 1500";
            using Process run = Process.Start(new ProcessStartInfo(exePath, args) { UseShellExecute = false, CreateNoWindow = true })
                ?? throw new InvalidOperationException("Failed to launch AOT binary.");

            long waitReady = Environment.TickCount64 + 4000;
            while (!File.Exists(readyPath) && Environment.TickCount64 < waitReady && !run.HasExited) { Thread.Sleep(25); }

            AgentIpcClient client = new(pipeName);
            IpcResponse ping = client.SendAsync(new IpcRequest(IpcActions.Ping), timeoutMs: 2000).GetAwaiter().GetResult();
            IpcResponse status = client.SendAsync(new IpcRequest(IpcActions.GetStatus), timeoutMs: 2000).GetAwaiter().GetResult();
            bool ipcOk = ping.Ok && status.Ok && (status.Status?.ActiveGroupCount ?? 0) >= 1;

            bool exited = run.WaitForExit(6000);
            if (!exited) { run.Kill(entireProcessTree: true); }
            bool createdStrip = File.Exists(readyPath)
                && File.ReadAllText(readyPath) is string readyJson
                && readyJson.Contains("StripHwnds", StringComparison.Ordinal)
                && !readyJson.Contains("\"StripHwnds\":[]", StringComparison.Ordinal);
            return exited && run.ExitCode == 0 && createdStrip && ipcOk
                ? $"Native AOT publish, live-strip, and same-user named-pipe round trip succeeded ({sizeMb:F2} MB)."
                : $"Native AOT published ({sizeMb:F2} MB) but smoke exited={exited} code={(exited ? run.ExitCode : -1)} strip={createdStrip} ipc={ipcOk} err={ping.Error ?? status.Error}.";
        }
        finally
        {
            BenchProbes.CleanupFixture(a);
            BenchProbes.CleanupFixture(b);
            if (Directory.Exists(dir)) { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
        }
    }

    private static string ExtractFirstError(string log)
    {
        foreach (string line in log.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Contains(" error ", StringComparison.OrdinalIgnoreCase))
            {
                return line.Trim();
            }
        }

        return "Native AOT publish failed; see artifacts/logs/aot-publish.log.";
    }

    private static void PrintSummary(Phase0BenchReport r, string reportPath)
    {
        Console.WriteLine($"Report saved: {reportPath}");
        foreach (ModeBenchResult m in r.InactiveModes)
        {
            Console.WriteLine($"Mode {m.Mode}: switch p50={m.SwitchP50Ms}ms p95={m.SwitchP95Ms}ms peek={m.InactivePeekDetected} min={m.InactiveMinimizedAtRest} vis={m.InactiveVisibleAtRest}");
        }
        foreach (ResourceBenchResult res in r.Resources)
        {
            Console.WriteLine($"Groups={res.GroupCount}: cpu={res.IdleCpuPercent}% privateMem={res.PrivateMemoryMb}MB");
        }
        Console.WriteLine($"Marginal MB/group (3->5): {r.MarginalMbPerGroup} MB");
        foreach (DragLagResult d in r.DragLag)
        {
            Console.WriteLine($"Drag {d.TargetHz}Hz: sync p50={d.SyncLatencyP50Ms}ms p95={d.SyncLatencyP95Ms}ms maxDelta={d.MaxPixelDelta}px timeouts={d.TimeoutCount}");
        }
        Console.WriteLine($"Leaks: start(h={r.LeakCheck.Start.HandleCount},gdi={r.LeakCheck.Start.GdiObjects},user={r.LeakCheck.Start.UserObjects},mb={r.LeakCheck.Start.PrivateMemoryMb}) -> end(h={r.LeakCheck.End.HandleCount},gdi={r.LeakCheck.End.GdiObjects},user={r.LeakCheck.End.UserObjects},mb={r.LeakCheck.End.PrivateMemoryMb})");
        foreach (BackdropProbeResult b in r.Backdrops)
        {
            Console.WriteLine($"Backdrop req={b.RequestedTier} eff={b.EffectiveTier} hr=0x{b.DwmHResult:X8} brush={b.WallpaperBrushAvailable} ({b.Note})");
        }
        Console.WriteLine($"AOT: ok={r.AotPublish.Succeeded} exit={r.AotPublish.ExitCode} {r.AotPublish.Summary}");
    }
}
