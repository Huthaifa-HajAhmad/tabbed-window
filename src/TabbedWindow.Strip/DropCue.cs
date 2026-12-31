using TabbedWindow.Core;

namespace TabbedWindow.Strip;

public enum DropCueKind
{
    /// <summary>The two windows would become a new group.</summary>
    NewGroup,
    /// <summary>The window would join a group that already has a strip.</summary>
    JoinGroup,
    /// <summary>The window below cannot be grouped.</summary>
    Refused
}

/// <summary>Everything the preview shows about one possible drop. All rectangles are screen pixels.</summary>
/// <param name="Area">The strip and the window that the dropped window would share.</param>
/// <param name="Strip">The strip of the group, which does not exist yet for a new group.</param>
/// <param name="NewTab">The place where the dropped window would get its tab.</param>
/// <param name="NewTabText">The text on that tab, or the reason why the drop is not possible.</param>
/// <param name="FirstTabText">The title of the window below. Only a new group shows it.</param>
public sealed record DropCue(
    DropCueKind Kind,
    PixelRect Area,
    PixelRect Strip,
    PixelRect NewTab,
    uint Dpi,
    string NewTabText,
    string FirstTabText = "")
{
    private const int MaxTabWidthDips = 240;

    public static DropCue ForNewGroup(StripPlacementResult place, PixelRect window, uint dpi, string firstTitle, string newTitle)
    {
        PixelRect strip = place.StripRect;
        int pad = DpiScale.DipToPixels((int)StripOverflowLayout.OuterPaddingDip, dpi);
        int width = Math.Min(DpiScale.DipToPixels(MaxTabWidthDips, dpi), (strip.Width - (3 * pad)) / 2);
        int left = strip.Left + (2 * pad) + width;
        PixelRect newTab = new(left, strip.Top + pad, left + width, strip.Bottom - pad);
        return new DropCue(DropCueKind.NewGroup, Join(strip, place.NudgedWindowRect ?? window), strip, newTab, dpi, newTitle, firstTitle);
    }

    public static DropCue ForGroup(PixelRect strip, PixelRect window, PixelRect newTab, uint dpi, string newTitle) =>
        new(DropCueKind.JoinGroup, Join(strip, window), strip, newTab, dpi, newTitle);

    public static DropCue ForRefusal(PixelRect strip, uint dpi, string reason) =>
        new(DropCueKind.Refused, strip, strip, strip, dpi, reason);

    private static PixelRect Join(PixelRect a, PixelRect b) =>
        new(Math.Min(a.Left, b.Left), Math.Min(a.Top, b.Top), Math.Max(a.Right, b.Right), Math.Max(a.Bottom, b.Bottom));
}
