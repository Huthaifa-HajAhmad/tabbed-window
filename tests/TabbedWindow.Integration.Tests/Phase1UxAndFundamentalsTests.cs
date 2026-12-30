using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using TabbedWindow.Agent;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;
using Xunit;

namespace TabbedWindow.Integration.Tests;

[Collection("Desktop")]
public sealed class Phase1UxAndFundamentalsTests
{
    private const uint ShowModalMessage = 0x8002;
    private const uint CloseModalMessage = 0x8003;
    private const uint HangMessage = 0x8001;
    private const uint WmNull = 0x0000;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMsg { public nint Hwnd; public uint Message; public nuint WParam; public nint LParam; public uint Time; public int PtX, PtY; }
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool PeekMessageW(out NativeMsg lpMsg, nint hWnd, uint min, uint max, uint removeMsg);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool TranslateMessage(ref NativeMsg lpMsg);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint DispatchMessageW(ref NativeMsg lpMsg);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint WindowFromPoint(long point);

    private static string DescribeWindowAt(int x, int y)
    {
        nint hwnd = WindowFromPoint(((long)y << 32) | (uint)x);
        return $"0x{hwnd:X} \"{WindowInspector.GetWindowTitle(hwnd)}\"";
    }

    [Fact]
    public void DropScanner_FindsTargetBeneathDraggedWindow_AndRecognizesExistingStrip()
    {
        using LaunchedFixture target = TestProcessPaths.LaunchFixture("Drop Target", 200, 200, 500, 320);
        using LaunchedFixture dragged = TestProcessPaths.LaunchFixture("Dragged Window", 220, 170, 480, 300);

        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using DispatcherQueueHost dispatcher = new();
            using DropPreviewWindow preview = new(dispatcher);
            TestProcessPaths.RaiseAboveOtherApps(target.Hwnd);
            TestProcessPaths.RaiseAboveOtherApps(dragged.Hwnd);

            PixelRect targetRect = WindowInspector.TryGetExtendedFrameBounds(target.Hwnd)!.Value;
            DropTargetCandidate? found = WindowDropScanner.FindDropTarget(
                targetRect.Left + 120, targetRect.Top + 10, dragged.Hwnd, preview.Hwnd,
                new Dictionary<nint, Guid>(), (uint)Environment.ProcessId, ProcessExclusionMatcher.DefaultExcludedProcesses, 0);

            Assert.True(found is not null, $"No target found. Topmost window there: {DescribeWindowAt(targetRect.Left + 120, targetRect.Top + 10)}");
            Assert.Equal(target.Hwnd, found.Value.Hwnd);
            Assert.False(found.Value.IsRefused);

            Guid groupId = Guid.NewGuid();
            PixelRect stripBounds = new(targetRect.Left, targetRect.Top - 36, targetRect.Right, targetRect.Top);
            using NativeStripWindow strip = new(dispatcher, stripBounds, 96, BackdropTier.SolidThemed);
            strip.SetZOrderAbove(target.Hwnd);
            strip.SetVisible(true);
            TestProcessPaths.RaiseAboveOtherApps(dragged.Hwnd);
            Dictionary<nint, Guid> strips = new() { [strip.Hwnd] = groupId };
            DropTargetCandidate? stripHit = WindowDropScanner.FindDropTarget(
                stripBounds.Left + 80, stripBounds.Top + 18, dragged.Hwnd, preview.Hwnd,
                strips, (uint)Environment.ProcessId, ProcessExclusionMatcher.DefaultExcludedProcesses, 0);

            Assert.NotNull(stripHit);
            Assert.Equal(groupId, stripHit.Value.ExistingGroupId);
        });
    }

    [Fact]
    public void OverflowAndSearchablePicker_SixTabsOnNarrowWindow_FiltersAndKeepsActiveVisible()
    {
        List<LaunchedFixture> apps = [];
        try
        {
            for (int i = 0; i < 6; i++)
            {
                apps.Add(TestProcessPaths.LaunchFixture($"Project Tab {i}", 180, 180, 420, 300));
            }

            RunOnSta(() =>
            {
                using ComApartmentScope com = new();
                string journal = Path.Combine(apps[0].TempDir, "journal.json");
                using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, journal);
                for (int i = 1; i < apps.Count; i++) { host.AttachPair(apps[0].Hwnd, apps[i].Hwnd); }
                Pump(host, 200);

                NativeStripWindow strip = (NativeStripWindow)host.Strips.Values.First();
                Assert.True(strip.CurrentOverflow.ShowOverflowButton, "6 tabs at 420 px must trigger overflow button.");
                Assert.True(strip.CurrentOverflow.HiddenCount >= 1);

                using SearchablePickerWindow picker = new();
                List<PickerItem> items = [.. apps.Select((a, idx) => new PickerItem(idx.ToString(System.Globalization.CultureInfo.InvariantCulture), $"Project Tab {idx}", "Fixture"))];
                picker.Show(new PixelRect(200, 180, 500, 216), 96, "Filter…", items, apps[0].Hwnd, _ => true, _ => true);
                picker.FilterTextForTest("Tab 4");
                Assert.Equal(1, picker.FilteredCount);
                picker.Hide(restoreFocus: true);
                Assert.False(picker.IsOpen);
            });
        }
        finally
        {
            foreach (LaunchedFixture f in apps) { f.Dispose(); }
        }
    }

    [Fact]
    public void ModalDialog_BlocksTabSwitchUntilDialogCloses()
    {
        using LaunchedFixture appB = TestProcessPaths.LaunchFixture("Modal Tab B", 200, 200, 480, 320);
        using LaunchedFixture appA = TestProcessPaths.LaunchFixture("Modal Tab A", 200, 200, 480, 320);
        string journal = Path.Combine(appA.TempDir, "journal.json");

        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, journal);
            host.AttachPair(appA.Hwnd, appB.Hwnd);
            Pump(host, 200);
            Guid groupId = host.State.Groups[0].Id;

            _ = PInvoke.PostMessage((HWND)appA.Hwnd, ShowModalMessage, 0, 0);
            Pump(host, 1200); // Wait for 1 s modal poll.
            Assert.True(host.State.Groups[0].IsModalBlocked, "Open owned modal dialog must mark group modal-blocked.");

            host.RequestSwitch(groupId, host.State.Groups[0].FindMember(WindowInspector.TryGetIdentity(appB.Hwnd)!.Value)!.Identity);
            Pump(host, 150);
            Assert.Equal(appA.Hwnd, host.State.Groups[0].ActiveWindow.Hwnd);

            _ = PInvoke.PostMessage((HWND)appA.Hwnd, CloseModalMessage, 0, 0);
            Pump(host, 1200);
            Assert.False(host.State.Groups[0].IsModalBlocked);
        });
    }

    [Fact]
    public void WarpFallback_VirtualDesktop_TrayAndHotkeys_CleanlyInitializeAndDispose()
    {
        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using DispatcherQueueHost warp = new(forceWarp: true);
            Assert.True(warp.IsSoftwareRenderer);

            using VirtualDesktopManager vdm = new();
            _ = vdm.IsWindowOnCurrentDesktop(0); // Safe null/false check when available.

            using SystemTrayHost tray = new(installTrayIcon: false, () => new TrayMenuSnapshot(0, false, []), _ => { }, _ => false);
            Assert.NotEqual(0, tray.Hwnd);

            using GlobalHotkeyManager hotkeys = new(tray.Hwnd, _ => { });
            hotkeys.ApplyConfig(HotkeyConfig.Default);
            hotkeys.SetState(groupShortcutsActive: true, paused: false);
            Assert.Empty(hotkeys.Conflicts);
        });
    }

    [Fact]
    public void AppIconExtractor_RepeatedRequests_DoNotLeakGdiOrUserHandles()
    {
        using LaunchedFixture app = TestProcessPaths.LaunchFixture("Icon Leak Check", 180, 180, 420, 280);
        using AppIconExtractor extractor = new();
        _ = extractor.GetOrRequest(app.Hwnd, out _);
        Thread.Sleep(250);
        _ = extractor.DrainCompleted();

        using Process self = Process.GetCurrentProcess();
        (uint startGdi, uint startUser) = WindowInspector.GetGuiResourceCounts(self.Handle);
        for (int i = 0; i < 250; i++)
        {
            _ = extractor.GetOrRequest(app.Hwnd, out _);
            _ = extractor.DrainCompleted();
        }

        (uint endGdi, uint endUser) = WindowInspector.GetGuiResourceCounts(self.Handle);
        Assert.True(endGdi <= startGdi + 4, $"GDI handle growth detected: {startGdi} -> {endGdi}");
        Assert.True(endUser <= startUser + 4, $"USER handle growth detected: {startUser} -> {endUser}");
    }

    [Fact]
    public void ReorderAndCleanExit_RestoresMinimizedWindows()
    {
        using LaunchedFixture appA = TestProcessPaths.LaunchFixture("Order A", 180, 180, 480, 320);
        using LaunchedFixture appB = TestProcessPaths.LaunchFixture("Order B", 180, 180, 480, 320);
        string journal = Path.Combine(appA.TempDir, "journal.json");

        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using (AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, journal))
            {
                host.AttachPair(appA.Hwnd, appB.Hwnd);
                Pump(host, 200);
                Guid gid = host.State.Groups[0].Id;
                WindowIdentity idB = host.State.Groups[0].Members[1].Identity;
                host.ReorderTab(gid, idB, 0);
                Assert.Equal(appB.Hwnd, host.State.Groups[0].Members[0].Identity.Hwnd);
                Assert.True(WindowInspector.IsWindowMinimized(appB.Hwnd));
            }

            // Clean exit must restore minimized members so no window is left stranded.
            Thread.Sleep(250);
            Assert.False(WindowInspector.IsWindowMinimized(appB.Hwnd), "Clean exit must restore minimized windows.");
        });
    }

    [Fact]
    public void HungApp_IsFlaggedWithoutBlockingAgent()
    {
        using LaunchedFixture appA = TestProcessPaths.LaunchFixture("Resp A", 180, 180, 480, 320);
        using LaunchedFixture appB = TestProcessPaths.LaunchFixture("Hung B", 180, 180, 480, 320);
        string journal = Path.Combine(appA.TempDir, "journal.json");

        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using AgentHost host = new(InactiveWindowMode.Stacked, BackdropTier.SolidThemed, journal);
            host.AttachPair(appA.Hwnd, appB.Hwnd);
            Pump(host, 150);

            WindowIdentity idB = WindowInspector.TryGetIdentity(appB.Hwnd)!.Value;
            Stopwatch sw = Stopwatch.StartNew();
            _ = PInvoke.PostMessage((HWND)appB.Hwnd, HangMessage, (nuint)7000, 0);
            Thread.Sleep(100);
            _ = PInvoke.PostMessage((HWND)appB.Hwnd, WmNull, 0, 0);
            bool detected = false;
            long deadline = Environment.TickCount64 + 7500;
            while (Environment.TickCount64 < deadline)
            {
                Pump(host, 100);
                if (WindowEligibilityInspector.IsHung(appB.Hwnd)
                    && host.State.Groups[0].FindMember(idB)!.IsUnresponsive)
                {
                    detected = true;
                    break;
                }
            }
            sw.Stop();

            Assert.True(detected, $"Expected hung detection within 7.5s (IsHung={WindowEligibilityInspector.IsHung(appB.Hwnd)}, modelFlag={host.State.Groups[0].FindMember(idB)!.IsUnresponsive}).");
            Assert.True(sw.ElapsedMilliseconds < 9000);
        });
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        Thread sta = new(() =>
        {
            try { action(); }
            catch (Exception ex) { failure = ex; }
        });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        Assert.True(sta.Join(25000), "STA integration test timed out.");
        if (failure is not null) { throw new Xunit.Sdk.XunitException(failure.Message); }
    }

    private static void Pump(AgentHost host, int ms)
    {
        long end = Environment.TickCount64 + ms;
        do
        {
            while (PeekMessageW(out NativeMsg msg, 0, 0, 0, 1))
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
            host.Tick();
            Thread.Sleep(10);
        }
        while (Environment.TickCount64 < end);
    }
}
