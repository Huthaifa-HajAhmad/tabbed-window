using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;

namespace TabbedWindow.Agent;

/// <summary>A place where the dragged window can be dropped.</summary>
/// <param name="Anchor">The window that the dragged window joins.</param>
/// <param name="InsertIndex">Position of the new tab. Null means after the last tab.</param>
internal sealed record DropTarget(DropTargetCandidate Found, TabGroup? Group, nint Anchor, int? InsertIndex, bool IsAddButton);

/// <summary>Finds out which window or group lies under the mouse during a drag, and describes the result as a picture.</summary>
internal sealed class DropTargetFinder(
    uint ownPid,
    nint previewHwnd,
    Func<AppState> getState,
    Func<Dictionary<Guid, ITabStrip>> getStrips,
    Func<IReadOnlyList<string>> getExcluded,
    Func<nint, bool>? isOnCurrentDesktop)
{
    private const int AddButtonMarginDips = 4;

    /// <summary>The "+" button accepts a window without the modifier key. Every other place needs the key.</summary>
    public DropTarget? Find(WindowIdentity source, int x, int y, bool isModifierDown)
    {
        TabGroup? own = getState().FindGroupByWindow(source);
        bool isAddButton = getStrips().Any(s => s.Key != own?.Id && IsOverAddButton(s.Value, x, y));
        // Looking through all windows costs time, so an ordinary window move does not do it.
        if (!isModifierDown && !isAddButton) { return null; }
        DropTarget? target = Resolve(FindTopmost(x, y, source.Hwnd, own), x, y);
        return isModifierDown || target?.IsAddButton == true ? target : null;
    }

    /// <summary>Finds the strip of another group for a dragged tab. No key is needed, as in a browser.</summary>
    public DropTarget? FindOtherStrip(WindowIdentity tab, int x, int y)
    {
        Guid? own = getState().FindGroupByWindow(tab)?.Id;
        if (own is null || !getStrips().Any(s => s.Key != own && WindowInspector.TryGetExtendedFrameBounds(s.Value.Hwnd)?.Contains(x, y) == true)) { return null; }
        // The windows of the own group stay where they are, so they can hide the other strip.
        DropTarget? target = Resolve(FindTopmost(x, y, dragged: 0, own: null), x, y);
        return target is { Found.ExistingGroupId: { } id } && id != own ? target : null;
    }

    /// <summary>The strip of a dragged group lies above its window, so the preview must lie above that strip.</summary>
    public nint GetTopWindow(WindowIdentity dragged) =>
        getState().FindGroupByWindow(dragged) is { ShouldHideStrip: false } own && getStrips().TryGetValue(own.Id, out ITabStrip? strip) ? strip.Hwnd : dragged.Hwnd;

    public DropCue Describe(DropTarget target, nint draggedHwnd, WindowExclusionReason draggedRefusal = WindowExclusionReason.None)
    {
        DropTargetCandidate found = target.Found;
        if (draggedRefusal != WindowExclusionReason.None)
        {
            PixelRect strip = found.ExistingGroupId is null ? ComputePlace(found).StripRect : found.TargetBounds;
            return DropCue.ForRefusal(strip, found.TargetDpi, draggedRefusal == WindowExclusionReason.Elevated
                ? "The window you are dragging runs as administrator and can't be grouped"
                : "The app you are dragging is excluded in Settings, under Rules");
        }

        string title = WindowInspector.GetWindowTitle(draggedHwnd);
        if (target.Group is { ShouldHideStrip: false } group && getStrips().TryGetValue(group.Id, out ITabStrip? view)
            && WindowInspector.TryGetExtendedFrameBounds(view.Hwnd) is { } stripBounds)
        {
            PixelRect slot = view.GetDropSlotScreenRect(target.InsertIndex ?? group.Members.Count);
            return DropCue.ForGroup(stripBounds, group.ActiveMember.Bounds, slot, found.TargetDpi, title);
        }

        StripPlacementResult place = ComputePlace(found);
        if (!found.IsRefused) { return DropCue.ForNewGroup(place, found.TargetBounds, found.TargetDpi, WindowInspector.GetWindowTitle(found.Hwnd), title); }
        return DropCue.ForRefusal(place.StripRect, found.TargetDpi, found.RefusedReason == WindowExclusionReason.Elevated
            ? "This window runs as administrator and can't be grouped"
            : "This app is excluded in Settings, under Rules");
    }

    private StripPlacementResult ComputePlace(DropTargetCandidate found) =>
        StripGeometry.ComputeDocked(found.TargetBounds, found.TargetWorkArea, found.TargetDpi, getState().StripGapDips, getState().StripHeightDips);

    private DropTargetCandidate? FindTopmost(int x, int y, nint dragged, TabGroup? own)
    {
        AppState state = getState();
        Dictionary<nint, Guid> strips = getStrips().ToDictionary(s => s.Value.Hwnd, s => s.Key);
        return WindowDropScanner.FindDropTarget(
            x, y, dragged, previewHwnd, strips, ownPid, getExcluded(), state.StripGapDips, isOnCurrentDesktop, state.StripHeightDips, GetOwnHwnds(own));
    }

    private DropTarget? Resolve(DropTargetCandidate? candidate, int x, int y)
    {
        if (candidate is not { } found) { return null; }
        // Only the strip on top counts. It can cover the button of another group.
        bool isAddButton = found.ExistingGroupId is { } top && IsOverAddButton(getStrips()[top], x, y);
        TabGroup? group = found.ExistingGroupId is { } id
            ? getState().FindGroupById(id)
            : WindowInspector.TryGetIdentity(found.Hwnd) is { } window ? getState().FindGroupByWindow(window) : null;
        int? index = found.ExistingGroupId is { } gid && !isAddButton ? getStrips()[gid].ComputeDropInsertIndex(x - found.TargetBounds.Left) : null;
        return new DropTarget(found, group, group?.ActiveWindow.Hwnd ?? found.Hwnd, index, isAddButton);
    }

    private static bool IsOverAddButton(ITabStrip strip, int x, int y)
    {
        PixelRect button = strip.GetAddButtonScreenRect();
        if (button.IsEmpty) { return false; }
        int margin = DpiScale.DipToPixels(AddButtonMarginDips, WindowInspector.GetWindowDpi(strip.Hwnd));
        return new PixelRect(button.Left - margin, button.Top - margin, button.Right + margin, button.Bottom + margin).Contains(x, y);
    }

    private HashSet<nint>? GetOwnHwnds(TabGroup? own)
    {
        if (own is null) { return null; }
        HashSet<nint> hwnds = [.. own.Members.Select(m => m.Identity.Hwnd)];
        if (getStrips().TryGetValue(own.Id, out ITabStrip? strip)) { hwnds.Add(strip.Hwnd); }
        return hwnds;
    }
}
