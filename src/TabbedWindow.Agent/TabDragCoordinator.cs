using TabbedWindow.Core;
using TabbedWindow.Strip;

namespace TabbedWindow.Agent;

/// <summary>Shows where a tab would land when the user drags it to the strip of another group, and moves it there on release.</summary>
internal sealed class TabDragCoordinator(DropTargetFinder finder, DropPreviewWindow preview, Func<bool> isPaused, Action<WindowIdentity, Guid, int?> moveTab)
{
    // The preview also belongs to window drags, so this class hides only what it has shown.
    private bool _isShowing;

    public void Hover(WindowIdentity tab, int screenX, int screenY)
    {
        if (FindTarget(tab, screenX, screenY) is not { } target) { Hide(); return; }
        _isShowing = true;
        preview.Show(finder.Describe(target, tab.Hwnd), target.Found.Hwnd);
    }

    public void Hide()
    {
        if (!_isShowing) { return; }
        _isShowing = false;
        preview.Hide();
    }

    /// <summary>Returns false when no other strip is there. The tab then becomes a window of its own.</summary>
    public bool TryDrop(WindowIdentity tab, int screenX, int screenY)
    {
        Hide();
        if (FindTarget(tab, screenX, screenY) is not { Group: { } group } target) { return false; }
        moveTab(tab, group.Id, target.InsertIndex);
        return true;
    }

    private DropTarget? FindTarget(WindowIdentity tab, int x, int y) => isPaused() ? null : finder.FindOtherStrip(tab, x, y);
}
