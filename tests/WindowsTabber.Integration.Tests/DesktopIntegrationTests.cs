using System.Diagnostics;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;
using WindowsTabber.Agent;
using WindowsTabber.Core;
using WindowsTabber.Platform;
using WindowsTabber.Strip;
using Xunit;

namespace WindowsTabber.Integration.Tests;

[CollectionDefinition("Desktop", DisableParallelization = true)]
public sealed class DesktopTestGroup;

/// <summary>
/// Real-desktop tests driving FixtureApp windows, Composition strips, UI Automation, and crash recovery.
/// </summary>
[Collection("Desktop")]
public sealed class DesktopIntegrationTests
{
    private const uint HangMessage = 0x8001;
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

    [Fact]
    public void GroupAndSwitch_CreatesNonActivatingStripAboveActiveWindow()
    {
        using LaunchedFixture appA = TestProcessPaths.LaunchFixture("Alpha App", 160, 180);
        using LaunchedFixture appB = TestProcessPaths.LaunchFixture("Beta App", 260, 220);

        using StaAgentRunner runner = StaAgentRunner.Start(InactiveWindowMode.Stacked, BackdropTier.SolidThemed, appA.Hwnd, appB.Hwnd);
        nint stripHwnd = runner.SingleStripHwnd;

        int exStyle = PInvoke.GetWindowLong((HWND)stripHwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
        Assert.NotEqual(0, exStyle & (int)WINDOW_EX_STYLE.WS_EX_NOACTIVATE);
        Assert.NotEqual(0, exStyle & (int)WINDOW_EX_STYLE.WS_EX_TOOLWINDOW);

        PixelRect anchor = WindowInspector.TryGetExtendedFrameBounds(appA.Hwnd)!.Value;
        PixelRect strip = WindowInspector.TryGetExtendedFrameBounds(stripHwnd)!.Value;
        int expectedHeight = StripGeometry.StripHeightPixels(WindowInspector.GetWindowDpi(appA.Hwnd));
        Assert.InRange(Math.Abs(strip.Bottom - anchor.Top), 0, 2);
        Assert.InRange(Math.Abs(strip.Height - expectedHeight), 0, 2);

        runner.RequestSwitchTo(appB.Hwnd);
        Assert.True(runner.WaitForSwitchQueuedOrActive(appB.Hwnd, 1000));
    }

    [Fact]
    public void HungWindow_DoesNotBlockNonBlockingPlacementCalls()
    {
        using LaunchedFixture appA = TestProcessPaths.LaunchFixture("Responsive App", 160, 180);
        using LaunchedFixture appB = TestProcessPaths.LaunchFixture("Hung App", 240, 220);

        _ = PInvoke.PostMessage((HWND)appB.Hwnd, HangMessage, (nuint)3000, 0);
        Thread.Sleep(150);

        WindowController controller = new();
        Stopwatch sw = Stopwatch.StartNew();
        controller.MoveWindowAsync(appB.Hwnd, new PixelRect(260, 240, 900, 660));
        controller.StackBehindAsync(appB.Hwnd, appA.Hwnd, new PixelRect(160, 180, 800, 600));
        sw.Stop();

        Assert.True(sw.ElapsedMilliseconds < 150, $"Expected non-blocking placement (< 150 ms), got {sw.ElapsedMilliseconds} ms.");
    }

    [Fact]
    public void UiAutomation_ExposesTabTree_AndSelectsTab()
    {
        using LaunchedFixture appA = TestProcessPaths.LaunchFixture("Tab One", 160, 180);
        using LaunchedFixture appB = TestProcessPaths.LaunchFixture("Tab Two", 240, 220);

        using StaAgentRunner runner = StaAgentRunner.Start(InactiveWindowMode.Stacked, BackdropTier.SolidThemed, appA.Hwnd, appB.Hwnd);

        (int controlType, List<UiaTabSnapshot> initialTabs) = UiaTestClient.InspectStrip(runner.SingleStripHwnd);
        Assert.Equal((int)Windows.Win32.UI.Accessibility.UIA_CONTROLTYPE_ID.UIA_TabControlTypeId, controlType);
        Assert.Equal(2, initialTabs.Count);
        Assert.Equal("Tab One", initialTabs[0].Name);
        Assert.True(initialTabs[0].IsSelected);
        Assert.Equal("Tab Two", initialTabs[1].Name);
        Assert.False(initialTabs[1].IsSelected);

        _ = UiaTestClient.InspectStrip(runner.SingleStripHwnd, selectTabName: "Tab Two");
        Assert.True(runner.WaitForSelectionSignal(appB.Hwnd, 1000));
    }

    [Fact]
    public void ForceKillAgent_LeavesWindowsReachable_AndJournalValid()
    {
        using LaunchedFixture appA = TestProcessPaths.LaunchFixture("Crash Safe A", 160, 180);
        using LaunchedFixture appB = TestProcessPaths.LaunchFixture("Crash Safe B", 240, 220);

        string tempDir = Path.Combine(Path.GetTempPath(), $"wt-crash-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        string journalPath = Path.Combine(tempDir, "journal.json");
        string readyPath = Path.Combine(tempDir, "agent-ready.json");

        try
        {
            string args = $"--inactive-mode A --backdrop 3 --attach-hwnds {appA.Hwnd},{appB.Hwnd} --journal-path \"{journalPath}\" --ready-file \"{readyPath}\"";
            using Process agent = Process.Start(new ProcessStartInfo(TestProcessPaths.AgentExe, args) { UseShellExecute = false, CreateNoWindow = true })
                ?? throw new InvalidOperationException("Failed to start Agent.");

            long[] strips = TestProcessPaths.WaitForStripHwnds(readyPath);
            Assert.Single(strips);

            agent.Kill(entireProcessTree: false);
            Assert.True(agent.WaitForExit(5000));

            Assert.True(WindowInspector.IsWindowAlive(appA.Hwnd));
            Assert.True(WindowInspector.IsWindowAlive(appB.Hwnd));
            Assert.True(WindowInspector.IsWindowVisible(appA.Hwnd) || WindowInspector.IsWindowMinimized(appA.Hwnd));
            Assert.True(WindowInspector.IsWindowVisible(appB.Hwnd) || WindowInspector.IsWindowMinimized(appB.Hwnd));

            RecoveryJournal journal = new(journalPath);
            JournalDocument? doc = journal.TryLoad();
            Assert.NotNull(doc);
            IReadOnlyList<JournalGroupEntry> live = RecoveryJournal.ReconcileLiveGroups(doc, WindowInspector.TryGetIdentity);
            Assert.Single(live);
            Assert.Equal(2, live[0].Members.Count);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch (IOException) { }
            }
        }
    }

    private sealed class StaAgentRunner : IDisposable
    {
        private readonly Thread _thread;
        private readonly ManualResetEventSlim _ready = new(false);
        private volatile bool _stop;
        private nint _stripHwnd;
        private nint _pendingSwitchHwnd;
        private volatile nint _observedActiveOrPending;
        private volatile nint _lastStripSelected;
        private Exception? _startupError;

        public nint SingleStripHwnd => _stripHwnd;

        public void RequestSwitchTo(nint hwnd) => Interlocked.Exchange(ref _pendingSwitchHwnd, hwnd);

        public bool WaitForSelectionSignal(nint targetHwnd, int timeoutMs)
        {
            long deadline = Environment.TickCount64 + timeoutMs;
            while (Environment.TickCount64 < deadline)
            {
                if (_lastStripSelected == targetHwnd || _observedActiveOrPending == targetHwnd) { return true; }
                Thread.Sleep(10);
            }
            return false;
        }

        public bool WaitForSwitchQueuedOrActive(nint targetHwnd, int timeoutMs)
        {
            long deadline = Environment.TickCount64 + timeoutMs;
            while (Environment.TickCount64 < deadline)
            {
                if (_observedActiveOrPending == targetHwnd) { return true; }
                Thread.Sleep(10);
            }
            return false;
        }

        private StaAgentRunner(InactiveWindowMode mode, BackdropTier backdrop, nint hwndA, nint hwndB)
        {
            string journal = Path.Combine(Path.GetTempPath(), $"wt-sta-{Guid.NewGuid():N}.json");
            _thread = new Thread(() => Run(mode, backdrop, hwndA, hwndB, journal)) { IsBackground = true };
            _thread.SetApartmentState(ApartmentState.STA);
            _thread.Start();
            if (!_ready.Wait(10000)) { throw new TimeoutException("STA agent failed to start."); }
            if (_startupError is not null) { throw new InvalidOperationException("STA agent startup failed.", _startupError); }
        }

        public static StaAgentRunner Start(InactiveWindowMode mode, BackdropTier backdrop, nint hwndA, nint hwndB) =>
            new(mode, backdrop, hwndA, hwndB);

        private void Run(InactiveWindowMode mode, BackdropTier backdrop, nint hwndA, nint hwndB, string journalPath)
        {
            try
            {
                using AgentHost host = new(mode, backdrop, journalPath);
                host.AttachPair(hwndA, hwndB);
                ITabStrip strip = host.Strips.Values.First();
                strip.TabSelected += id => _lastStripSelected = id.Hwnd;
                _stripHwnd = strip.Hwnd;
                _ready.Set();

                while (!_stop)
                {
                    while (PeekMessageW(out NativeMsg msg, 0, 0, 0, PmRemove))
                    {
                        if (msg.Message == WmQuit) { _stop = true; break; }
                        TranslateMessage(ref msg);
                        DispatchMessageW(ref msg);
                    }

                    nint switchTo = Interlocked.Exchange(ref _pendingSwitchHwnd, 0);
                    if (switchTo != 0 && host.State.Groups.Count > 0)
                    {
                        TabGroup g = host.State.Groups[0];
                        TabMember? member = g.Members.FirstOrDefault(m => m.Identity.Hwnd == switchTo);
                        if (member is not null) { host.RequestSwitch(g.Id, member.Identity); }
                    }

                    if (host.State.Groups.Count > 0)
                    {
                        TabGroup g = host.State.Groups[0];
                        _observedActiveOrPending = g.PendingActiveWindow?.Hwnd ?? g.ActiveWindow.Hwnd;
                    }

                    host.Tick();
                    Thread.Sleep(5);
                }
            }
            catch (Exception ex)
            {
                _startupError = ex;
                _ready.Set();
            }
        }

        public void Dispose()
        {
            _stop = true;
            _thread.Join(5000);
            _ready.Dispose();
        }
    }
}
