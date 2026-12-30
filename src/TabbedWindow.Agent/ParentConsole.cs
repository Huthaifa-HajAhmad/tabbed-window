using System.Runtime.InteropServices;

namespace TabbedWindow.Agent;

/// <summary>
/// The agent is a Windows program, so Windows does not give it a terminal. Options such as
/// --version still need to print, so they borrow the terminal they were started from.
/// </summary>
internal static class ParentConsole
{
    private const int StandardOutput = -11;
    private const uint ParentProcess = 0xFFFFFFFF;

    public static void Attach()
    {
        // A script that captures the output has already connected it, and that connection must stay.
        if (GetStdHandle(StandardOutput) is 0 or -1) { _ = AttachConsole(ParentProcess); }
    }

    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern nint GetStdHandle(int handle);
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern bool AttachConsole(uint processId);
}
