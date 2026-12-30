using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TabbedWindow.Settings;

/// <summary>The few classic Windows functions that WinUI has no version of.</summary>
internal static class NativeWindow
{
    private const int ShowRestored = 9; // SW_RESTORE

    public static double GetScale(nint hwnd) => GetDpiForWindow(hwnd) / 96.0;

    /// <summary>Shows the main window of another Settings process.</summary>
    public static void BringToFront(uint processId)
    {
        nint hwnd;
        try
        {
            using Process other = Process.GetProcessById((int)processId);
            hwnd = other.MainWindowHandle;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { return; } // It closed a moment ago.
        if (hwnd == 0) { return; }
        if (IsIconic(hwnd)) { _ = ShowWindowAsync(hwnd, ShowRestored); }
        _ = SetForegroundWindow(hwnd);
    }

    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool ShowWindowAsync(nint hwnd, int command);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool SetForegroundWindow(nint hwnd);
}
