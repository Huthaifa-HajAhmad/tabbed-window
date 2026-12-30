using System.Runtime.InteropServices;
using TabbedWindow.Core;
using TabbedWindow.Strip;
using Xunit;
using static TabbedWindow.Integration.Tests.Phase2IpcAndRulesTests;

namespace TabbedWindow.Integration.Tests;

/// <summary>Checks the strip together with the small window that continues it into the round corners.</summary>
[Collection("Desktop")]
public sealed class StripWindowTests
{
    private const uint PreviousInOrder = 3, OwnerNoZOrder = 0x0004;
    private const uint WmLeftButtonDown = 0x0201, WmWindowPosChanging = 0x0046;

    private delegate nint WindowProc(nint hwnd, uint msg, nuint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPosition { public nint Hwnd, After; public int X, Y, Width, Height; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern nint FindWindowExW(nint parent, nint after, string className, string? title);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint pid);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetCapture();
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SendMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint CallWindowProcW(nint previous, nint hwnd, uint msg, nuint wParam, nint lParam);

    [Fact]
    public void RepeatedZOrderRequest_ChangesNothing_WhenTheOrderIsAlreadyRight()
    {
        using LaunchedFixture app = TestProcessPaths.LaunchFixture("Order Anchor", 220, 240, 500, 300);
        WithStrip(strip =>
        {
            strip.SetZOrderAbove(app.Hwnd);
            nint fill = OwnCornerFills().Single();
            Assert.Equal(fill, GetWindow(app.Hwnd, PreviousInOrder));
            Assert.Equal(strip.Hwnd, GetWindow(fill, PreviousInOrder));

            int stripChanges = CountOrderChanges(strip.Hwnd, () => strip.SetZOrderAbove(app.Hwnd));
            int fillChanges = CountOrderChanges(fill, () => strip.SetZOrderAbove(app.Hwnd));

            Assert.Equal((0, 0), (stripChanges, fillChanges));
        });
    }

    [Fact]
    public void Strip_StillMoves_WhenItsCornerPieceIsGone() => WithStrip(strip =>
    {
        Assert.True(DestroyWindow(OwnCornerFills().Single()));

        strip.SetBounds(new PixelRect(300, 260, 800, 296), 96);

        Assert.True(GetWindowRect(strip.Hwnd, out NativeRect rect));
        Assert.Equal((300, 260, 800), (rect.Left, rect.Top, rect.Right));
    });

    [Fact]
    public void DestroyedStripWindow_TakesItsCornerPieceWithIt() => WithStrip(strip =>
    {
        Assert.Single(OwnCornerFills());

        Assert.True(DestroyWindow(strip.Hwnd));

        Assert.Empty(OwnCornerFills());
    });

    [Fact]
    public void CornerPiece_ShowsOnlyWhereTheStripTouchesTheWindow() => WithStrip(strip =>
    {
        nint fill = OwnCornerFills().Single();
        strip.SetVisible(true);
        Assert.True(IsWindowVisible(fill));

        strip.ApplyVisualOptions(StripVisualOptions.Default with { TabStyle = TabStripStyle.Floating });
        Assert.False(IsWindowVisible(fill), "Floating has no strip background to continue.");
        strip.ApplyVisualOptions(StripVisualOptions.Default with { StripGapDips = 6 });
        Assert.False(IsWindowVisible(fill), "With a gap the strip does not touch the window.");
        strip.ApplyVisualOptions(StripVisualOptions.Default);
        Assert.True(IsWindowVisible(fill));

        strip.SetBounds(new PixelRect(220, 204, 232, 240), 96);
        Assert.False(IsWindowVisible(fill), "The strip is too narrow for two corners.");
        strip.SetBounds(new PixelRect(220, 204, 720, 240), 96);
        Assert.True(IsWindowVisible(fill));
    });

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void PressedTab_IsLetGo_WhenTheTabsChangeUnderTheMouse(int remainingFrom)
    {
        TabStripItem[] tabs = [.. Enumerable.Range(1, 3).Select(i => new TabStripItem(new WindowIdentity(i, 1, i), $"Tab {i}", IsActive: i == 1))];
        WithStrip(strip =>
        {
            strip.UpdateState(new TabStripViewModel(Guid.NewGuid(), tabs, false));
            _ = SendMessageW(strip.Hwnd, WmLeftButtonDown, 1, (15 << 16) | 250); // The second tab.
            Assert.Equal(strip.Hwnd, GetCapture());

            strip.UpdateState(new TabStripViewModel(Guid.NewGuid(), [.. tabs.Skip(remainingFrom - 1).Where(t => t != tabs[1])], false));

            Assert.Equal(0, GetCapture());
        });
    }

    private static void WithStrip(Action<NativeStripWindow> test) => RunOnSta(() =>
    {
        using DispatcherQueueHost dispatcher = new();
        using NativeStripWindow strip = new(dispatcher, new PixelRect(220, 204, 720, 240), 96, BackdropTier.SolidThemed);
        test(strip);
    });

    private static List<nint> OwnCornerFills()
    {
        List<nint> found = [];
        for (nint hwnd = FindWindowExW(0, 0, "TabbedWindow.StripCornerFill", null); hwnd != 0; hwnd = FindWindowExW(0, hwnd, "TabbedWindow.StripCornerFill", null))
        {
            _ = GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == (uint)Environment.ProcessId) { found.Add(hwnd); }
        }

        return found;
    }

    // Windows tells a window about every requested change. This listens for changes of its place in the window order.
    private static int CountOrderChanges(nint hwnd, Action action)
    {
        int changes = 0;
        nint original = 0;
        WindowProc listener = (h, msg, w, l) =>
        {
            if (msg == WmWindowPosChanging && (Marshal.PtrToStructure<WindowPosition>(l).Flags & OwnerNoZOrder) == 0) { changes++; }
            return CallWindowProcW(original, h, msg, w, l);
        };
        original = SetWindowLongPtrW(hwnd, -4, Marshal.GetFunctionPointerForDelegate(listener)); // GWLP_WNDPROC
        action();
        _ = SetWindowLongPtrW(hwnd, -4, original);
        GC.KeepAlive(listener);
        return changes;
    }
}
