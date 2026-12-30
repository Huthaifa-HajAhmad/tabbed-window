using TabbedWindow.Core;

namespace TabbedWindow.Agent;

/// <summary>
/// Puts the two windows of the --demo mode back in their starting positions. When the narrow
/// window is not the active tab yet, the layout waits until the tab switch has finished.
/// </summary>
internal sealed class DemoLayoutCoordinator(
    Func<AppState> getState,
    Action<WindowEvent> dispatch,
    Action<WindowIdentity, WindowIdentity, PixelRect, PixelRect> applyBounds)
{
    private (nint Narrow, nint Wide, PixelRect NarrowBounds, PixelRect WideBounds)? _pending;

    public void Reset(nint narrowHwnd, nint wideHwnd, PixelRect narrowBounds, PixelRect wideBounds, InactiveWindowMode? newMode)
    {
        if (newMode is { } mode && mode != getState().InactiveMode) { dispatch(new InactiveModeChanged(mode)); }
        if (FindPair(narrowHwnd, wideHwnd) is not { } pair) { return; }
        if (pair.Group.ActiveWindow.Hwnd != narrowHwnd)
        {
            _pending = (narrowHwnd, wideHwnd, narrowBounds, wideBounds);
            dispatch(new SwitchTabRequested(pair.Group.Id, pair.Narrow));
            return;
        }

        _pending = null;
        applyBounds(pair.Narrow, pair.Wide, narrowBounds, wideBounds);
    }

    public void OnActiveTabChanged()
    {
        if (_pending is not { } p || FindPair(p.Narrow, p.Wide) is not { } pair || pair.Group.ActiveWindow.Hwnd != p.Narrow) { return; }
        _pending = null;
        applyBounds(pair.Narrow, pair.Wide, p.NarrowBounds, p.WideBounds);
    }

    public void OnActivationFailed(Guid groupId)
    {
        if (getState().Groups is [var first, ..] && first.Id == groupId) { _pending = null; }
    }

    private (TabGroup Group, WindowIdentity Narrow, WindowIdentity Wide)? FindPair(nint narrowHwnd, nint wideHwnd)
    {
        if (getState().Groups is not [var group, ..]) { return null; }
        TabMember? narrow = group.Members.FirstOrDefault(m => m.Identity.Hwnd == narrowHwnd);
        TabMember? wide = group.Members.FirstOrDefault(m => m.Identity.Hwnd == wideHwnd);
        return narrow is null || wide is null ? null : (group, narrow.Identity, wide.Identity);
    }
}
