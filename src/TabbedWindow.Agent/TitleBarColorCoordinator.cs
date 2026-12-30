using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;

namespace TabbedWindow.Agent;

/// <summary>
/// Keeps the color of each strip equal to the title bar of its active window. Only the Blended style with the theme Classic needs this.
/// It reads the colors shortly after another window comes to the front, and then every two seconds.
/// </summary>
internal sealed class TitleBarColorCoordinator
{
    // Windows needs a moment to draw a window that was just restored.
    private const int FirstReadDelayMs = 150, NextReadDelayMs = 2000;
    private readonly Dictionary<WindowIdentity, RgbColor> _known = [];
    private nint _front;
    private long _nextReadTickMs;

    public void Tick(AppState state, IReadOnlyDictionary<Guid, ITabStrip> strips, StripVisualOptions options)
    {
        if (options.TabStyle != TabStripStyle.Blended || !options.Look.FollowsTitleBar) { return; }
        long now = Environment.TickCount64;
        nint front = WindowInspector.GetForegroundHwnd();
        if (front != _front) { _front = front; _nextReadTickMs = now + FirstReadDelayMs; }
        bool isReadDue = now >= _nextReadTickMs;
        if (isReadDue) { _nextReadTickMs = now + NextReadDelayMs; ForgetUngrouped(state); }

        foreach (TabGroup group in state.Groups)
        {
            if (group.ShouldHideStrip) { continue; }
            if (isReadDue) { Read(group.ActiveWindow); }
            if (strips.TryGetValue(group.Id, out ITabStrip? strip)) { strip.SetTitleBarColor(_known.TryGetValue(group.ActiveWindow, out RgbColor color) ? color : null); }
        }
    }

    private void ForgetUngrouped(AppState state)
    {
        foreach (WindowIdentity window in _known.Keys) { if (state.FindGroupByWindow(window) is null) { _known.Remove(window); } }
    }

    private void Read(WindowIdentity window)
    {
        nint hwnd = window.Hwnd;
        if (WindowInspector.TryGetExtendedFrameBounds(hwnd) is { } bounds && TitleBarColorReader.TryRead(hwnd, bounds, WindowInspector.GetWindowDpi(hwnd)) is { } color) { _known[window] = color; }
    }
}
