using System.Diagnostics;
using System.Runtime.InteropServices;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using Xunit;

namespace TabbedWindow.Integration.Tests;

[Collection("Desktop")]
public sealed class SettingsLayoutTests
{
    // At some window sizes near 1042 DIP, WinUI once placed the page too far to the right and cut off its controls.
    [Fact]
    public void ControlsAtTheRightEdge_AreNeverCutOff_WhenTheWindowChangesItsWidth()
    {
        using Phase4SettingsTests.TempFolder temp = new();
        using Process settings = Process.Start(new ProcessStartInfo(
            TestProcessPaths.SettingsExe,
            $"--pipe-name \"wt-no-pipe-{Guid.NewGuid():N}\" --settings-path \"{temp.File("s.json")}\" --workspaces-path \"{temp.File("w.json")}\" --page workspaces")
        { UseShellExecute = false })!;
        try
        {
            Assert.True(SpinWait.SpinUntil(() => { settings.Refresh(); return settings.MainWindowHandle != 0; }, 10000), "The Settings window did not open.");
            nint window = settings.MainWindowHandle;
            Assert.True(SpinWait.SpinUntil(() => UiaTestClient.FindBounds(window, "SaveButton") is { IsEmpty: false }, 8000), "The page did not open.");
            double scale = WindowInspector.GetWindowDpi(window) / 96.0;

            foreach (int width in new[] { 1000, 1042, 1100, 1042, 700 })
            {
                Assert.True(SetWindowPos(window, 0, 40, 40, (int)(width * scale), (int)(740 * scale), 0x0014)); // SWP_NOZORDER | SWP_NOACTIVATE
                Thread.Sleep(500); // The page needs a moment for its new layout.

                PixelRect frame = WindowInspector.TryGetExtendedFrameBounds(window)!.Value, button = UiaTestClient.FindBounds(window, "SaveButton")!.Value;
                Assert.True(button.Width >= 40 * scale, $"At {width}, only {button.Width} px of the button are visible.");
                Assert.True(frame.Right - button.Right >= 30 * scale, $"At {width}, the button ends {frame.Right - button.Right} px before the window edge.");
            }
        }
        finally
        {
            _ = settings.CloseMainWindow();
            if (!settings.WaitForExit(5000)) { settings.Kill(); _ = settings.WaitForExit(2000); }
        }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
}
