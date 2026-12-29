using System.Diagnostics;
using WindowsTabber.Agent;
using WindowsTabber.Core;
using WindowsTabber.Platform;
using WindowsTabber.Strip;

namespace WindowsTabber.Bench;

internal static class BenchStressProbes
{
    public static DragLagResult RunDragProbe(int targetHz)
    {
        var a = BenchProbes.LaunchFixture($"Drag A {targetHz}", 160, 180, 520, 360);
        var b = BenchProbes.LaunchFixture($"Drag B {targetHz}", 160, 180, 520, 360);
        string journal = Path.Combine(a.Dir, "journal.json");
        int frameMs = Math.Max(1, (int)Math.Round(1000.0 / targetHz));

        try
        {
            using AgentHost host = new(InactiveWindowMode.Stacked, BackdropTier.SolidThemed, journal);
            host.AttachPair(a.Hwnd, b.Hwnd);
            BenchProbes.Pump(host, 150);

            nint stripHwnd = host.Strips.Values.First().Hwnd;
            WindowController wc = new();
            List<double> latencies = [];
            int maxDelta = 0;
            int timeouts = 0;

            for (int i = 0; i < 40; i++)
            {
                PixelRect next = new(160 + (i * 6), 180 + (i * 2), 680 + (i * 6), 540 + (i * 2));
                int delta = MeasureSyncStep(host, wc, a.Hwnd, stripHwnd, next, out double syncMs, out bool timedOut);
                latencies.Add(syncMs);
                if (timedOut) { timeouts++; }
                else { maxDelta = Math.Max(maxDelta, delta); }
                WaitSpinUntil(frameMs);
            }

            latencies.Sort();
            return new DragLagResult(targetHz, Math.Round(BenchProbes.Percentile(latencies, 50), 2), Math.Round(BenchProbes.Percentile(latencies, 95), 2), maxDelta, timeouts);
        }
        finally
        {
            BenchProbes.CleanupFixture(a);
            BenchProbes.CleanupFixture(b);
        }
    }

    public static LeakBenchResult RunLeakProbe()
    {
        LeakSnapshot start;
        LeakSnapshot mid;
        LeakSnapshot settled;

        using (DispatcherQueueHost dispatcher = new())
        {
            for (int w = 0; w < 20; w++) { RunSingleStripCycle(dispatcher, w); }
            start = TakeSnapshot(dispatcher, 0);
            mid = start;

            for (int i = 1; i <= 1000; i++)
            {
                RunSingleStripCycle(dispatcher, i);
                if (i % 10 == 0) { BenchProbes.Pump(null, 0); }
                if (i == 500) { mid = TakeSnapshot(dispatcher, 500); }
            }

            _ = TakeSnapshot(dispatcher, 1000);
            BenchProbes.Pump(null, 2000);
            settled = TakeSnapshot(dispatcher, 1001);
            Console.WriteLine($"Leaks settled (+2s): h={settled.HandleCount}, gdi={settled.GdiObjects}, user={settled.UserObjects}, mb={settled.PrivateMemoryMb}");
        }

        LeakSnapshot afterDispose = TakeSnapshot(null, 1002);
        Console.WriteLine($"AfterHostDispose: h={afterDispose.HandleCount}, gdi={afterDispose.GdiObjects}, user={afterDispose.UserObjects}, mb={afterDispose.PrivateMemoryMb}");
        return new LeakBenchResult(start, mid, settled, afterDispose);
    }

    public static List<BackdropProbeResult> RunBackdropProbe()
    {
        using DispatcherQueueHost dispatcher = new();
        using NativeStripWindow strip = new(dispatcher, new PixelRect(100, 100, 600, 136), 96, BackdropTier.SolidThemed);
        List<BackdropProbeResult> results = [];

        foreach (BackdropTier tier in new[] { BackdropTier.SystemTransient, BackdropTier.BlurredWallpaper, BackdropTier.SolidThemed })
        {
            strip.SetBackdropTier(tier);
            BackdropResult r = strip.LastBackdropResult;
            results.Add(new BackdropProbeResult((int)tier, (int)r.EffectiveTier, r.DwmHResult, r.WallpaperBrushAvailable, r.Note));
        }

        return results;
    }

    private static int MeasureSyncStep(AgentHost host, WindowController wc, nint appHwnd, nint stripHwnd, PixelRect next, out double syncMs, out bool timedOut)
    {
        Stopwatch sw = Stopwatch.StartNew();
        wc.MoveWindowAsync(appHwnd, next);
        int delta = int.MaxValue;
        timedOut = true;
        while (sw.Elapsed.TotalMilliseconds < 50.0)
        {
            BenchProbes.Pump(host, 0);
            if (WindowInspector.TryGetExtendedFrameBounds(appHwnd) is { } winRect && WindowInspector.TryGetExtendedFrameBounds(stripHwnd) is { } stripRect)
            {
                delta = Math.Abs(stripRect.Bottom - winRect.Top) + Math.Abs(stripRect.Left - winRect.Left);
                if (Math.Abs(winRect.Left - next.Left) <= 2 && Math.Abs(winRect.Top - next.Top) <= 2 && delta <= 1)
                {
                    timedOut = false;
                    break;
                }
            }
            Thread.Yield();
        }
        sw.Stop();
        syncMs = sw.Elapsed.TotalMilliseconds;
        return delta == int.MaxValue ? -1 : delta;
    }

    private static void WaitSpinUntil(int frameMs)
    {
        long end = Stopwatch.GetTimestamp() + (Stopwatch.Frequency * frameMs / 1000);
        while (Stopwatch.GetTimestamp() < end) { Thread.Yield(); }
    }

    private static void RunSingleStripCycle(DispatcherQueueHost dispatcher, int index)
    {
        using NativeStripWindow strip = new(dispatcher, new PixelRect(100, 100, 620, 136), 96, BackdropTier.SolidThemed);
        TabStripViewModel model = new(Guid.NewGuid(), [new(new(1, 1, 1), $"Tab A {index}", true), new(new(2, 2, 2), $"Tab B {index}", false)], false);
        strip.UpdateState(model);
        strip.SetBounds(new PixelRect(120, 120, 740, 156), 96);
        strip.SetBounds(new PixelRect(140, 140, 880, 194), 144);
        strip.SetVisible(true);
        strip.SetVisible(false);
    }

    private static LeakSnapshot TakeSnapshot(DispatcherQueueHost? dispatcher, int cycle)
    {
        if (dispatcher is not null)
        {
            var commit = dispatcher.Compositor.RequestCommitAsync();
            long deadline = Environment.TickCount64 + 1000;
            while (commit.Status == Windows.Foundation.AsyncStatus.Started && Environment.TickCount64 < deadline)
            {
                BenchProbes.Pump(null, 5);
            }
            dispatcher.TrimGraphicsMemory();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        BenchProbes.Pump(null, 150);
        using Process self = Process.GetCurrentProcess();
        self.Refresh();
        (uint gdi, uint user) = WindowInspector.GetGuiResourceCounts(self.Handle);
        return new LeakSnapshot(cycle, self.HandleCount, gdi, user, Math.Round(self.PrivateMemorySize64 / (1024.0 * 1024.0), 2));
    }
}
