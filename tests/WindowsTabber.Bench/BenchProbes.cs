using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using WindowsTabber.Agent;
using WindowsTabber.Core;
using WindowsTabber.Platform;
using WindowsTabber.Strip;

namespace WindowsTabber.Bench;

internal static class BenchProbes
{
    private const uint WmQuit = 0x0012;
    private const uint PmRemove = 0x0001;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMsg { public nint Hwnd; public uint Message; public nuint WParam; public nint LParam; public uint Time; public int PtX; public int PtY; }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool PeekMessageW(out NativeMsg lpMsg, nint hWnd, uint min, uint max, uint removeMsg);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool TranslateMessage(ref NativeMsg lpMsg);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint DispatchMessageW(ref NativeMsg lpMsg);

    public static string RepoRoot { get; } = LocateRepoRoot();
    public static string FixtureExe => Path.Combine(RepoRoot, "tests", "WindowsTabber.FixtureApp", "bin", "Release", "net10.0-windows10.0.26100.0", "WindowsTabber.FixtureApp.exe");
    public static string AgentExe => Path.Combine(RepoRoot, "src", "WindowsTabber.Agent", "bin", "Release", "net10.0-windows10.0.26100.0", "WindowsTabber.Agent.exe");

    public static void Pump(AgentHost? host, int durationMs)
    {
        long end = Environment.TickCount64 + durationMs;
        do
        {
            while (PeekMessageW(out NativeMsg msg, 0, 0, 0, PmRemove))
            {
                if (msg.Message == WmQuit) { return; }
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }

            host?.Tick();
            if (durationMs > 0) { Thread.Sleep(1); }
        }
        while (Environment.TickCount64 < end);
    }

    public static (Process Proc, nint Hwnd, string Dir) LaunchFixture(string title, int x, int y, int w = 320, int h = 240, int minW = 200, int minH = 140, bool translucent = false)
    {
        string dir = Path.Combine(Path.GetTempPath(), $"wt-bench-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string ready = Path.Combine(dir, "ready.json");
        string args = $"--title \"{title}\" --x {x} --y {y} --width {w} --height {h} --min-width {minW} --min-height {minH} --ready-file \"{ready}\"";
        if (translucent) { args += " --translucent"; }

        Process proc = Process.Start(new ProcessStartInfo(FixtureExe, args) { UseShellExecute = false })
            ?? throw new InvalidOperationException("Failed to start FixtureApp.");

        long deadline = Environment.TickCount64 + 8000;
        while (Environment.TickCount64 < deadline)
        {
            if (File.Exists(ready))
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(ready));
                return (proc, (nint)doc.RootElement.GetProperty("Hwnd").GetInt64(), dir);
            }
            Thread.Sleep(20);
        }

        proc.Kill(entireProcessTree: true);
        throw new TimeoutException($"FixtureApp '{title}' did not write ready file.");
    }

    public static void CleanupFixture((Process Proc, nint Hwnd, string Dir) f)
    {
        if (!f.Proc.HasExited) { f.Proc.Kill(entireProcessTree: true); f.Proc.WaitForExit(3000); }
        f.Proc.Dispose();
        if (Directory.Exists(f.Dir)) { try { Directory.Delete(f.Dir, recursive: true); } catch (IOException) { } }
    }

    public static ModeBenchResult RunModeProbe(InactiveWindowMode mode)
    {
        var a = LaunchFixture($"Bench A ({mode})", 140, 160, w: 320, h: 240, minW: 200, minH: 140);
        var b = LaunchFixture($"Bench B ({mode})", 180, 180, w: 380, h: 260, minW: 380, minH: 260, translucent: true);
        string journal = Path.Combine(a.Dir, "journal.json");

        try
        {
            using AgentHost host = new(mode, BackdropTier.SolidThemed, journal);
            host.AttachPair(a.Hwnd, b.Hwnd);
            Pump(host, 200);

            bool inactiveMin = WindowInspector.IsWindowMinimized(b.Hwnd);
            bool inactiveVis = WindowInspector.IsWindowVisible(b.Hwnd);
            PixelRect rectA = WindowInspector.TryGetExtendedFrameBounds(a.Hwnd) ?? default;
            PixelRect rectB = WindowInspector.TryGetExtendedFrameBounds(b.Hwnd) ?? default;
            bool peekDetected = !inactiveMin && inactiveVis && (rectB.Width > rectA.Width + 2 || rectB.Height > rectA.Height + 2);

            List<double> switchTimes = [];
            WindowController wc = new();
            for (int i = 0; i < 30; i++)
            {
                nint target = (i % 2 == 0) ? b.Hwnd : a.Hwnd;
                Stopwatch sw = Stopwatch.StartNew();
                WindowController.ShowNoActivateAsync(target);
                wc.MoveWindowAsync(target, rectA);
                _ = WindowController.ActivateWindow(target);
                Pump(host, 0);
                sw.Stop();
                switchTimes.Add(sw.Elapsed.TotalMilliseconds);
            }

            switchTimes.Sort();
            return new ModeBenchResult(mode.ToString(), Percentile(switchTimes, 50), Percentile(switchTimes, 95), rectA.Width, 380, peekDetected, inactiveMin, inactiveVis);
        }
        finally
        {
            CleanupFixture(a);
            CleanupFixture(b);
        }
    }

    public static ResourceBenchResult RunResourceProbe(int groupCount)
    {
        List<(Process Proc, nint Hwnd, string Dir)> fixtures = [];
        string dir = Path.Combine(Path.GetTempPath(), $"wt-res-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        string journal = Path.Combine(dir, "journal.json");
        string ready = Path.Combine(dir, "ready.json");

        try
        {
            List<long> hwnds = [];
            for (int i = 0; i < groupCount * 2; i++)
            {
                var f = LaunchFixture($"Res {i}", 120 + ((i / 2) * 80), 140 + ((i % 2) * 30), 420, 260);
                fixtures.Add(f);
                hwnds.Add(f.Hwnd);
            }

            string args = $"--inactive-mode A --backdrop 3 --no-tray --no-hotkeys --attach-hwnds {string.Join(',', hwnds)} --journal-path \"{journal}\" --ready-file \"{ready}\"";
            using Process agent = Process.Start(new ProcessStartInfo(AgentExe, args) { UseShellExecute = false, CreateNoWindow = true })
                ?? throw new InvalidOperationException("Failed to start Agent.");

            long deadline = Environment.TickCount64 + 8000;
            while (Environment.TickCount64 < deadline && !File.Exists(ready)) { Thread.Sleep(25); }
            Thread.Sleep(1000);

            agent.Refresh();
            TimeSpan cpuStart = agent.TotalProcessorTime;
            Stopwatch wall = Stopwatch.StartNew();
            Thread.Sleep(5000);
            wall.Stop();
            agent.Refresh();
            TimeSpan cpuDelta = agent.TotalProcessorTime - cpuStart;

            double cpuPct = (cpuDelta.TotalMilliseconds / (wall.Elapsed.TotalMilliseconds * Environment.ProcessorCount)) * 100.0;
            double privateMb = agent.PrivateMemorySize64 / (1024.0 * 1024.0);

            agent.Kill(entireProcessTree: false);
            agent.WaitForExit(3000);
            return new ResourceBenchResult(groupCount, Math.Round(cpuPct, 4), Math.Round(privateMb, 2));
        }
        finally
        {
            foreach (var f in fixtures) { CleanupFixture(f); }
            if (Directory.Exists(dir)) { try { Directory.Delete(dir, recursive: true); } catch (IOException) { } }
        }
    }

    internal static double Percentile(List<double> sorted, double pct)
    {
        if (sorted.Count == 0) { return 0; }
        int idx = Math.Clamp((int)Math.Ceiling((pct / 100.0) * sorted.Count) - 1, 0, sorted.Count - 1);
        return Math.Round(sorted[idx], 2);
    }

    private static string LocateRepoRoot()
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "WindowsTabber.sln"))) { return dir.FullName; }
        }
        return Environment.CurrentDirectory;
    }
}
