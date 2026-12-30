using TabbedWindow.Core;
using TabbedWindow.Platform;

namespace TabbedWindow.Agent;

/// <summary>
/// Remembers the app window that the user worked with before the taskbar or one of our menus came to the front.
/// "This window" in the tray menu means that window.
/// </summary>
internal sealed class LastAppWindow
{
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private WindowIdentity? _window;
    private nint _front;
    private IReadOnlyList<string>? _excluded;

    public void Observe(nint front, IReadOnlyList<string> excludedProcesses)
    {
        if (front == _front && ReferenceEquals(excludedProcesses, _excluded)) { return; } // Nothing changed since the last look.
        _front = front;
        _excluded = excludedProcesses;
        WindowEligibilityResult result = WindowEligibilityInspector.EvaluateEligibility(front, _ownPid, excludedProcesses);
        if (result.IsEligible) { _window = WindowInspector.TryGetIdentity(front); }
        // The user is in an app that cannot be grouped. "This window" must not mean an older window then.
        else if (result.Reason is WindowExclusionReason.ExcludedProcess or WindowExclusionReason.Elevated) { _window = null; }
    }

    /// <summary>The window, or 0 when there is none, it closed or it is minimized.</summary>
    public nint Hwnd => _window is { } id && WindowInspector.TryGetIdentity(id.Hwnd) == id && !WindowInspector.IsWindowMinimized(id.Hwnd) ? id.Hwnd : 0;
}
