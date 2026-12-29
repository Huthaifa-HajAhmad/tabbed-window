using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindowsTabber.Agent;
using WindowsTabber.Core;
using WindowsTabber.Platform;
using WindowsTabber.Strip;
using Xunit;

namespace WindowsTabber.Integration.Tests;

/// <summary>
/// Real-desktop visual pixel and Z-order regression tests proving backdrop glass
/// actually blurs behind a non-activating strip and strip stacking never leaps over other apps.
/// </summary>
[Collection("Desktop")]
public sealed unsafe class VisualAndBehaviorTests
{
    private const string SplitBgClass = "WindowsTabber.TestSplitBg";
    private static bool s_bgClassRegistered;

    [Fact]
    public void BackdropTier1_BlursUnderlyingColors_WhileTier3IsFlat()
    {
        Exception? failure = null;
        Thread sta = new(() =>
        {
            try { RunBackdropPixelProof(); }
            catch (Exception ex) { failure = ex; }
        });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        Assert.True(sta.Join(15000), "Backdrop pixel test timed out.");
        if (failure is not null) { throw new Xunit.Sdk.XunitException(failure.Message); }
    }

    [Fact]
    public void SetZOrderAbove_WhenAlreadyAboveAnchor_DoesNotJumpOverUnrelatedWindow()
    {
        using LaunchedFixture anchor = TestProcessPaths.LaunchFixture("Z Anchor", 220, 220, 500, 300);
        using LaunchedFixture unrelated = TestProcessPaths.LaunchFixture("Z Unrelated", 200, 200, 540, 340);

        Exception? failure = null;
        Thread sta = new(() =>
        {
            try
            {
                using DispatcherQueueHost dispatcher = new();
                using NativeStripWindow strip = new(dispatcher, new PixelRect(220, 184, 720, 220), 96, BackdropTier.SolidThemed);
                strip.SetZOrderAbove(anchor.Hwnd);
                strip.SetVisible(true);
                // Place unrelated window strictly above both strip and anchor.
                _ = SetWindowPos(unrelated.Hwnd, 0, 0, 0, 0, 0, 0x0013u);
                PumpMessages(60);

                // Calling SetZOrderAbove again when strip is already immediately above anchor must be a no-op.
                strip.SetZOrderAbove(anchor.Hwnd);
                PumpMessages(60);

                Assert.True(IsWindowAbove(unrelated.Hwnd, strip.Hwnd), "Strip jumped above an unrelated window.");
            }
            catch (Exception ex) { failure = ex; }
        });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        Assert.True(sta.Join(15000), "Z-order test timed out.");
        if (failure is not null) { throw new Xunit.Sdk.XunitException(failure.Message); }
    }

    [Fact]
    public void SetInactiveMode_LiveSwitch_MinimizesAndRestoresInactiveWindow()
    {
        // Launch appB before appA so appA starts as the foreground window (active tab) rather than appB.
        using LaunchedFixture appB = TestProcessPaths.LaunchFixture("ModeA Inactive", 160, 160, 520, 340);
        using LaunchedFixture appA = TestProcessPaths.LaunchFixture("ModeA Active", 160, 160, 520, 340);
        string journal = Path.Combine(appA.TempDir, "journal.json");

        Exception? failure = null;
        Thread sta = new(() =>
        {
            try
            {
                using AgentHost host = new(InactiveWindowMode.Stacked, BackdropTier.SolidThemed, journal);
                host.AttachPair(appA.Hwnd, appB.Hwnd);
                PumpMessages(host, 150);

                WindowController wc = new();
                PixelRect moved = new(320, 240, 840, 580);
                wc.MoveWindowAsync(appA.Hwnd, moved);
                PumpMessages(host, 150);

                // Verify live switching from Mode A -> C minimizes inactive tab and C -> A restores it without stealing focus.
                nint fgBeforeModeC = WindowInspector.GetForegroundHwnd();
                host.SetInactiveMode(InactiveWindowMode.AlwaysMinimized);
                PumpMessages(host, 200);
                nint fgWhileMinimized = WindowInspector.GetForegroundHwnd();
                Assert.True(WindowInspector.IsWindowMinimized(appB.Hwnd), "Switching live to Mode C must minimize inactive tab.");

                host.SetInactiveMode(InactiveWindowMode.Stacked);
                PumpMessages(host, 300);
                nint fgAfterRestore = WindowInspector.GetForegroundHwnd();
                Assert.False(WindowInspector.IsWindowMinimized(appB.Hwnd), "Switching live back to Mode A must restore inactive tab without focus steal.");
                Assert.True(fgAfterRestore != appB.Hwnd, $"Restoring appB ({appB.Hwnd}) must not steal focus (appA={appA.Hwnd}, fgBeforeModeC={fgBeforeModeC}, fgWhileMin={fgWhileMinimized}, fgAfter={fgAfterRestore}).");
            }
            catch (Exception ex) { failure = ex; }
        });
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();
        Assert.True(sta.Join(15000), "Live mode switch test timed out.");
        if (failure is not null) { throw new Xunit.Sdk.XunitException(failure.Message); }
    }

    private static void RunBackdropPixelProof()
    {
        if (!StripBackdropController.IsTransparencyAvailable()) { return; }

        EnsureSplitBgRegistered();
        nint bgHwnd = CreateWindowExW(0x08000080u, SplitBgClass, "SplitBg", 0x80000000u, 200, 200, 400, 120, 0, 0, GetModuleHandleW(null), 0);
        Assert.NotEqual(0, bgHwnd);
        try
        {
            ShowWindow(bgHwnd, 4); // SW_SHOWNOACTIVATE
            UpdateWindow(bgHwnd);
            // Put split background cleanly at top of normal band for pixel sampling.
            _ = SetWindowPos(bgHwnd, (nint)(-1), 200, 200, 400, 120, 0x0010u); // HWND_TOPMOST | SWP_NOACTIVATE

            using DispatcherQueueHost dispatcher = new();
            using NativeStripWindow strip = new(dispatcher, new PixelRect(200, 240, 600, 276), 96, BackdropTier.SystemTransient);
            _ = SetWindowPos(strip.Hwnd, (nint)(-1), 200, 240, 400, 36, 0x0010u);
            strip.SetVisible(true);
            PumpMessages(250);
            (byte bglr, byte bglg, byte bglb) = SampleScreen(240, 210);
            (byte bgrr, byte bgrg, byte bgrb) = SampleScreen(560, 210);

            (byte lr, byte lg, byte lb) = SampleScreen(240, 258);
            (byte rr, byte rg, byte rb) = SampleScreen(560, 258);
            Assert.True(lr > rr + 20, $"Tier 1 live glass should transmit red on the left (left R={lr}, right R={rr}, left RGB=({lr},{lg},{lb}), right RGB=({rr},{rg},{rb}), bgLeft=({bglr},{bglg},{bglb}), bgRight=({bgrr},{bgrg},{bgrb}), warp={dispatcher.IsSoftwareRenderer}, backdrop={strip.LastBackdropResult}).");
            Assert.True(rb > lb + 20, $"Tier 1 live glass should transmit blue on the right (left B={lb}, right B={rb}).");

            strip.SetBackdropTier(BackdropTier.SolidThemed);
            PumpMessages(250);
            (byte slr, byte slg, byte slb) = SampleScreen(240, 258);
            (byte srr, byte srg, byte srb) = SampleScreen(560, 258);
            Assert.Equal((slr, slg, slb), (srr, srg, srb));
        }
        finally
        {
            DestroyWindow(bgHwnd);
        }
    }

    private static (byte R, byte G, byte B) SampleScreen(int x, int y)
    {
        nint hdc = GetDC(0);
        try
        {
            uint colorRef = GetPixel(hdc, x, y);
            return ((byte)(colorRef & 0xFF), (byte)((colorRef >> 8) & 0xFF), (byte)((colorRef >> 16) & 0xFF));
        }
        finally
        {
            _ = ReleaseDC(0, hdc);
        }
    }

    private static bool IsWindowAbove(nint upper, nint lower)
    {
        nint cursor = GetWindow(upper, 2); // GW_HWNDNEXT
        while (cursor != 0)
        {
            if (cursor == lower) { return true; }
            cursor = GetWindow(cursor, 2);
        }
        return false;
    }

    private static void PumpMessages(int durationMs) => PumpMessages(null, durationMs);

    private static void PumpMessages(AgentHost? host, int durationMs)
    {
        long end = Environment.TickCount64 + durationMs;
        do
        {
            while (PeekMessageW(out NativeMsg msg, 0, 0, 0, 1))
            {
                TranslateMessage(ref msg);
                DispatchMessageW(ref msg);
            }
            host?.Tick();
            Thread.Sleep(5);
        }
        while (Environment.TickCount64 < end);
    }

    private static void EnsureSplitBgRegistered()
    {
        if (s_bgClassRegistered) { return; }
        fixed (char* name = SplitBgClass)
        {
            WndClassExW cls = new() { Size = (uint)sizeof(WndClassExW), WndProc = &BgWndProc, Instance = GetModuleHandleW(null), ClassName = name };
            Assert.NotEqual((ushort)0, RegisterClassExW(&cls));
        }
        s_bgClassRegistered = true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint BgWndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        try
        {
            if (msg == 0x000F) // WM_PAINT
            {
                PaintStruct ps;
                nint hdc = BeginPaint(hwnd, &ps);
                try
                {
                    NativeRect left = new() { Left = 0, Top = 0, Right = 200, Bottom = 120 };
                    NativeRect right = new() { Left = 200, Top = 0, Right = 400, Bottom = 120 };
                    nint red = CreateSolidBrush(0x000000FFu);
                    nint blue = CreateSolidBrush(0x00FF0000u);
                    try
                    {
                        _ = FillRect(hdc, &left, red);
                        _ = FillRect(hdc, &right, blue);
                    }
                    finally
                    {
                        if (blue != 0) { _ = DeleteObject(blue); }
                        if (red != 0) { _ = DeleteObject(red); }
                    }
                }
                finally
                {
                    EndPaint(hwnd, &ps);
                }
                return 0;
            }
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
        catch
        {
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeMsg { public nint Hwnd; public uint Message; public nuint WParam; public nint LParam; public uint Time; public int PtX, PtY; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct PaintStruct { public nint Hdc; public int Erase; public NativeRect Paint; public int Restore, IncUpdate; public fixed byte Reserved[32]; }
    [StructLayout(LayoutKind.Sequential)] private struct WndClassExW { public uint Size, Style; public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> WndProc; public int ClsExtra, WndExtra; public nint Instance, Icon, Cursor, Background; public char* MenuName, ClassName; public nint SmallIcon; }

    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern nint GetModuleHandleW(char* name);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern ushort RegisterClassExW(WndClassExW* cls);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool ShowWindow(nint hwnd, int cmd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool UpdateWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetWindow(nint hwnd, uint cmd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int ReleaseDC(nint hwnd, nint hdc);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint DefWindowProcW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint BeginPaint(nint hwnd, PaintStruct* ps);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool EndPaint(nint hwnd, PaintStruct* ps);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int FillRect(nint hdc, NativeRect* rect, nint brush);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool PeekMessageW(out NativeMsg lpMsg, nint hWnd, uint min, uint max, uint removeMsg);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool TranslateMessage(ref NativeMsg lpMsg);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint DispatchMessageW(ref NativeMsg lpMsg);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern uint GetPixel(nint hdc, int x, int y);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern nint CreateSolidBrush(uint color);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern bool DeleteObject(nint obj);
}
