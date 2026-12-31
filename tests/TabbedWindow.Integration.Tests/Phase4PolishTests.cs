using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using TabbedWindow.Agent;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;
using Xunit;

namespace TabbedWindow.Integration.Tests;

[Collection("Desktop")]
public sealed class Phase4PolishTests
{
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeMsg { public nint Hwnd; public uint Message; public nuint WParam; public nint LParam; public uint Time; public int PtX, PtY; }
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool PeekMessageW(out NativeMsg msg, nint hwnd, uint min, uint max, uint remove);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint DispatchMessageW(ref NativeMsg msg);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int ReleaseDC(nint hwnd, nint hdc);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern uint GetPixel(nint hdc, int x, int y);

    [Fact]
    public void Agent_IsAWindowsProgram_SoNoTerminalOpensWithIt()
    {
        using PEReader exe = new(File.OpenRead(TestProcessPaths.AgentExe));

        Assert.Equal(Subsystem.WindowsGui, exe.PEHeaders.PEHeader!.Subsystem);
    }

    [Fact]
    public void Agent_VersionOption_StillPrintsToAScript()
    {
        using Process agent = Process.Start(new ProcessStartInfo(TestProcessPaths.AgentExe, "--version") { RedirectStandardOutput = true, UseShellExecute = false })!;
        string output = agent.StandardOutput.ReadToEnd();

        Assert.True(agent.WaitForExit(10000));
        Assert.Equal(0, agent.ExitCode);
        Assert.Equal(AppVersionInfo.CurrentVersion, output.Trim());
    }

    [Fact]
    public void GroupWithList_LeavesOutWindowsAlreadyInTheSameGroup()
    {
        using LaunchedFixture active = TestProcessPaths.LaunchFixture("Polish Active", 180, 180, 480, 320);
        using LaunchedFixture sameGroup = TestProcessPaths.LaunchFixture("Polish Same Group", 200, 200, 480, 320);
        using LaunchedFixture outside = TestProcessPaths.LaunchFixture("Polish Outside", 220, 220, 480, 320);
        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, Path.Combine(active.TempDir, "journal.json"));
            host.AttachPair(active.Hwnd, sameGroup.Hwnd);
            Pump(host, 200);

            List<nint> candidates = [.. host.GetGroupableCandidates(active.Hwnd).Select(c => c.Identity.Hwnd)];

            Assert.Contains(outside.Hwnd, candidates);
            Assert.DoesNotContain(sameGroup.Hwnd, candidates);
        });
    }

    [Fact]
    public void StripColor_FillsTheRoundCornersOfTheWindow()
    {
        using LaunchedFixture backing = TestProcessPaths.LaunchFixture("Polish Backing", 120, 120, 800, 560, backgroundHex: "000000");
        using LaunchedFixture first = TestProcessPaths.LaunchFixture("Polish Corner A", 220, 240, 560, 320, backgroundHex: "000000");
        using LaunchedFixture second = TestProcessPaths.LaunchFixture("Polish Corner B", 220, 240, 560, 320, backgroundHex: "000000");
        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, Path.Combine(first.TempDir, "journal.json"));
            host.AttachPair(first.Hwnd, second.Hwnd);
            Pump(host, 700);
            Assert.True(GetWindowRect(host.Strips.Values.Single().Hwnd, out NativeRect strip));

            (int, int, int) stripColor = ReadPixel(strip.Right - 40, strip.Top + 12);
            int joinY = strip.Bottom + 1;

            AssertSimilar(stripColor, ReadPixel(strip.Left + 1, joinY));
            AssertSimilar(stripColor, ReadPixel(strip.Right - 2, joinY));
        });
    }

    [Fact]
    public void StripOutline_LooksLikeTheLineAroundTheWindow()
    {
        using LaunchedFixture backing = TestProcessPaths.LaunchFixture("Polish Backing", 120, 120, 800, 560, backgroundHex: "000000");
        using LaunchedFixture first = TestProcessPaths.LaunchFixture("Polish Edge A", 220, 240, 560, 320, backgroundHex: "000000");
        using LaunchedFixture second = TestProcessPaths.LaunchFixture("Polish Edge B", 220, 240, 560, 320, backgroundHex: "000000");
        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, Path.Combine(first.TempDir, "journal.json"));
            host.AttachPair(first.Hwnd, second.Hwnd);
            Pump(host, 700);
            Assert.True(GetWindowRect(host.Strips.Values.Single().Hwnd, out NativeRect strip));

            const int belowTheCorner = 20;
            foreach (int x in new[] { strip.Left, strip.Right - 1 })
            {
                (int R, int G, int B) windowLine = ReadPixel(x, strip.Bottom + belowTheCorner);
                for (int y = strip.Top + 14; y < strip.Bottom + belowTheCorner; y++)
                {
                    int difference = Math.Abs(windowLine.R - ReadPixel(x, y).R);
                    Assert.True(difference <= 12, $"The side line changes by {difference} at {y - strip.Bottom} from the bottom of the strip.");
                }
            }
        });
    }

    [Theory]
    [InlineData("0B5C2E", 0x0B, 0x5C, 0x2E, TabStripStyle.Blended)]
    [InlineData("F4E3C1", 0xF4, 0xE3, 0xC1, TabStripStyle.Blended)]
    [InlineData("0B5C2E", 0x0B, 0x5C, 0x2E, TabStripStyle.Connected)]
    [InlineData("0B5C2E", 0x0B, 0x5C, 0x2E, TabStripStyle.Pill)]
    public void Strip_TakesTheTitleBarColorOfItsActiveWindow(string titleBarHex, int r, int g, int b, TabStripStyle style)
    {
        using LaunchedFixture first = TestProcessPaths.LaunchFixture("Polish Blend A", 220, 240, 700, 320, titleBarHex: titleBarHex);
        using LaunchedFixture second = TestProcessPaths.LaunchFixture("Polish Blend B", 220, 240, 700, 320, titleBarHex: titleBarHex);
        RunOnSta(() =>
        {
            using ComApartmentScope com = new();
            using AgentHost host = new(InactiveWindowMode.AlwaysMinimized, BackdropTier.SolidThemed, Path.Combine(first.TempDir, "journal.json"),
                visualOptions: StripVisualOptions.Default with { TabStyle = style });
            host.AttachPair(first.Hwnd, second.Hwnd);
            Pump(host, 1200);
            NativeStripWindow strip = Assert.IsType<NativeStripWindow>(host.Strips.Values.Single());
            WindowIdentity active = host.State.Groups.Single().ActiveWindow;
            RgbColor? title = TitleBarColorReader.TryRead(active.Hwnd, WindowInspector.TryGetExtendedFrameBounds(active.Hwnd)!.Value, 96);
            Assert.True(title == strip.TitleBarColor, $"The strip has {strip.TitleBarColor}, the title bar {title}. Window in front there: {DescribeAppAt(560, 256)}.");
            Assert.Equal(new RgbColor((byte)r, (byte)g, (byte)b), title);
            if (style != TabStripStyle.Blended) { return; } // The other styles are meant to stand out from the title bar.
            Assert.True(GetWindowRect(strip.Hwnd, out NativeRect area));
            AssertNoVisibleSeam((r, g, b), area.Left + 1, area.Bottom);
            AssertNoVisibleSeam((r, g, b), area.Right - 8, area.Bottom);
        });
    }

    // Strip and title bar have the same color here, so any other color in the corner is a visible defect.
    private static void AssertNoVisibleSeam((int R, int G, int B) expected, int left, int stripBottom)
    {
        const int cornerWidth = 7;
        for (int y = stripBottom - 3; y < stripBottom + 8; y++)
        {
            for (int x = left; x < left + cornerWidth; x++)
            {
                (int R, int G, int B) actual = ReadPixel(x, y);
                int difference = Math.Max(Math.Abs(expected.R - actual.R), Math.Max(Math.Abs(expected.G - actual.G), Math.Abs(expected.B - actual.B)));
                Assert.True(difference <= 3, $"Expected {expected} at ({x - left}, {y - stripBottom}) from the corner, but found {actual}. Window in front there: {DescribeAppAt(x, y)}.");
            }
        }
    }

    private static string DescribeAppAt(int x, int y) =>
        WindowEligibilityInspector.TryGetProcessName(GetAncestor(WindowFromPoint(((long)y << 32) | (uint)x), 2)) ?? "unknown";

    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint WindowFromPoint(long point);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetAncestor(nint hwnd, uint kind);

    private static void AssertSimilar((int R, int G, int B) expected, (int R, int G, int B) actual)
    {
        int difference = Math.Max(Math.Abs(expected.R - actual.R), Math.Max(Math.Abs(expected.G - actual.G), Math.Abs(expected.B - actual.B)));
        // The window's shadow and its smoothed edge change the color a little.
        Assert.True(difference <= 70, $"Expected a color near {expected}, but found {actual}.");
    }

    private static (int R, int G, int B) ReadPixel(int x, int y)
    {
        nint screen = GetDC(0);
        uint color = GetPixel(screen, x, y);
        _ = ReleaseDC(0, screen);
        return ((int)(color & 0xFF), (int)((color >> 8) & 0xFF), (int)((color >> 16) & 0xFF));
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
        Assert.True(sta.Join(25000), "The window test timed out.");
        if (failure is not null) { throw new Xunit.Sdk.XunitException(failure.ToString()); }
    }

    private static void Pump(AgentHost? host, int ms)
    {
        long end = Environment.TickCount64 + ms;
        do
        {
            while (PeekMessageW(out NativeMsg msg, 0, 0, 0, 1)) { _ = DispatchMessageW(ref msg); }
            host?.Tick();
            Thread.Sleep(10);
        }
        while (Environment.TickCount64 < end);
    }
}
