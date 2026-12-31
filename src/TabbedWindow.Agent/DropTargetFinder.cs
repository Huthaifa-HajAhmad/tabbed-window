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
        AppState state = getState();
        TabGroup? own = state.FindGroupByWindow(source);
        bool isAddButton = IsOverAddButton(own, x, y);
        // Looking through all windows costs time, so an ordinary window move does not do it.
        if (!isModifierDown && !isAddButton) { return null; }

        Dictionary<nint, Guid> strips = getStrips().ToDictionary(s => s.Value.Hwnd, s => s.Key);
        if (WindowDropScanner.FindDropTarget(
            x, y, source.Hwnd, previewHwnd, strips, ownPid, getExcluded(), state.StripGapDips, isOnCurrentDesktop, state.StripHeightDips,
            GetOwnHwnds(own)) is not { } found) { return null; }

        // Another window can cover the button.
        isAddButton &= found.ExistingGroupId is not null;
        if (!isModifierDown && !isAddButton) { return null; }
        TabGroup? group = found.ExistingGroupId is { } id
            ? state.FindGroupById(id)
            : WindowInspector.TryGetIdentity(found.Hwnd) is { } window ? state.FindGroupByWindow(window) : null;
        int? index = found.ExistingGroupId is { } gid && !isAddButton ? getStrips()[gid].ComputeDropInsertIndex(x - found.TargetBounds.Left) : null;
        return new DropTarget(found, group, group?.ActiveWindow.Hwnd ?? found.Hwnd, index, isAddButton);
    }

    public DropCue Describe(DropTarget target, nint draggedHwnd)
    {
        DropTargetCandidate found = target.Found;
        string title = WindowInspector.GetWindowTitle(draggedHwnd);
        if (target.Group is { } group && getStrips().TryGetValue(group.Id, out ITabStrip? strip)
            && WindowInspector.TryGetExtendedFrameBounds(strip.Hwnd) is { } stripBounds)
        {
            PixelRect slot = strip.GetDropSlotScreenRect(target.InsertIndex ?? group.Members.Count);
            return DropCue.ForGroup(stripBounds, group.ActiveMember.Bounds, slot, found.TargetDpi, title);
        }

        StripPlacementResult place = StripGeometry.ComputeDocked(found.TargetBounds, found.TargetWorkArea, found.TargetDpi, getState().StripGapDips, getState().StripHeightDips);
        if (!found.IsRefused) { return DropCue.ForNewGroup(place, found.TargetBounds, found.TargetDpi, WindowInspector.GetWindowTitle(found.Hwnd), title); }
        return DropCue.ForRefusal(place.StripRect, found.TargetDpi, found.RefusedReason == WindowExclusionReason.Elevated
            ? "This window runs as administrator and can't be grouped"
            : "This app is excluded in Settings");
    }

    private bool IsOverAddButton(TabGroup? own, int x, int y)
    {
        foreach ((Guid id, ITabStrip strip) in getStrips())
        {
            PixelRect button = strip.GetAddButtonScreenRect();
            if (id == own?.Id || button.IsEmpty) { continue; }
            int margin = DpiScale.DipToPixels(AddButtonMarginDips, WindowInspector.GetWindowDpi(strip.Hwnd));
            if (new PixelRect(button.Left - margin, button.Top - margin, button.Right + margin, button.Bottom + margin).Contains(x, y)) { return true; }
        }

        return false;
    }

    private HashSet<nint>? GetOwnHwnds(TabGroup? own)
    {
        if (own is null) { return null; }
        HashSet<nint> hwnds = [.. own.Members.Select(m => m.Identity.Hwnd)];
        if (getStrips().TryGetValue(own.Id, out ITabStrip? strip)) { hwnds.Add(strip.Hwnd); }
        return hwnds;
    }
}
