using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TabbedWindow.Settings;

/// <summary>The few classic Windows functions that WinUI has no version of.</summary>
internal static class NativeWindow
{
    private const int ShowRestored = 9; // SW_RESTORE

    public static double GetScale(nint hwnd) => GetDpiForWindow(hwnd) / 96.0;

    /// <summary>Shows the Settings window that is already open.</summary>
    public static void BringOtherSettingsWindowToFront()
    {
        using Process self = Process.GetCurrentProcess();
        foreach (Process other in Process.GetProcessesByName(self.ProcessName))
        {
            using (other)
            {
                nint hwnd = other.Id == self.Id || other.SessionId != self.SessionId ? 0 : other.MainWindowHandle;
                if (hwnd == 0) { continue; }
                if (IsIconic(hwnd)) { _ = ShowWindowAsync(hwnd, ShowRestored); }
                _ = SetForegroundWindow(hwnd);
            }
        }
    }

    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool ShowWindowAsync(nint hwnd, int command);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool SetForegroundWindow(nint hwnd);
}
