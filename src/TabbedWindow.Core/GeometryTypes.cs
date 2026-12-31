namespace TabbedWindow.Core;

/// <summary>
/// Axis-aligned rectangle in physical screen pixels (right and bottom are exclusive).
/// </summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Contains(int x, int y) =>
        x >= Left && x < Right && y >= Top && y < Bottom;
}

/// <summary>
/// DPI (dots per inch) scaling helpers. Standard 100% Windows scaling is 96 DPI.
/// </summary>
public static class DpiScale
{
    public const uint BaselineDpi = 96;

    public static int DipToPixels(int dips, uint dpi)
    {
        uint safeDpi = dpi == 0 ? BaselineDpi : dpi;
        return (int)Math.Round(dips * (safeDpi / (double)BaselineDpi), MidpointRounding.AwayFromZero);
    }
}

/// <summary>
/// Calculated tab-strip rectangle plus an optional adjusted target window rectangle.
/// </summary>
public readonly record struct StripPlacementResult(PixelRect StripRect, PixelRect? NudgedWindowRect);

/// <summary>
/// Pure geometry rules for placing the 36-DIP tab strip outside a target window frame.
/// DIP means device-independent pixel, which scales automatically with monitor DPI.
/// </summary>
public static class StripGeometry
{
    public const int StripHeightDips = 36;
    public const int CompactStripHeightDips = 30;
    public const int MaxStripGapDips = 12;

    public static int GetStripHeightDips(TabStripStyle style) =>
        style == TabStripStyle.Compact ? CompactStripHeightDips : StripHeightDips;

    public static int StripHeightPixels(uint dpi, int stripHeightDips = StripHeightDips) =>
        DpiScale.DipToPixels(Math.Clamp(stripHeightDips, CompactStripHeightDips, StripHeightDips), dpi);

    public static int StripGapPixels(int stripGapDips, uint dpi) =>
        DpiScale.DipToPixels(Math.Clamp(stripGapDips, 0, MaxStripGapDips), dpi);

    public static StripPlacementResult ComputeDocked(PixelRect windowRect, PixelRect workArea, uint dpi, int stripGapDips = 0, int stripHeightDips = StripHeightDips)
    {
        int stripHeight = StripHeightPixels(dpi, stripHeightDips);
        int gapPx = StripGapPixels(stripGapDips, dpi);
        int totalReserve = stripHeight + gapPx;
        int desiredStripTop = windowRect.Top - totalReserve;

        if (desiredStripTop >= workArea.Top)
        {
            PixelRect strip = new(windowRect.Left, desiredStripTop, windowRect.Right, windowRect.Top - gapPx);
            return new StripPlacementResult(strip, null);
        }

        // Not enough space above the window, so clamp the strip to the top of the work area,
        // nudge the window down, and clamp its bottom edge so snapped windows stay above the taskbar.
        int clampedTop = workArea.Top;
        int newWindowTop = clampedTop + totalReserve;
        int shiftY = newWindowTop - windowRect.Top;
        int clampedBottom = Math.Min(workArea.Bottom, windowRect.Bottom + shiftY);

        PixelRect clampedStrip = new(windowRect.Left, clampedTop, windowRect.Right, clampedTop + stripHeight);
        PixelRect nudgedWindow = new(windowRect.Left, newWindowTop, windowRect.Right, clampedBottom);
        return new StripPlacementResult(clampedStrip, nudgedWindow);
    }

    public static StripPlacementResult ComputeReservedTop(PixelRect area, uint dpi, int stripGapDips = 0, int stripHeightDips = StripHeightDips)
    {
        int stripHeight = StripHeightPixels(dpi, stripHeightDips);
        int gapPx = StripGapPixels(stripGapDips, dpi);
        int stripBottom = Math.Min(area.Bottom, area.Top + stripHeight);
        int windowTop = Math.Min(area.Bottom, stripBottom + gapPx);
        PixelRect strip = new(area.Left, area.Top, area.Right, stripBottom);
        PixelRect window = new(area.Left, windowTop, area.Right, area.Bottom);
        return new StripPlacementResult(strip, window);
    }

    /// <summary>True for a maximized window, and for one that has the same size.</summary>
    public static bool FillsWorkArea(PixelRect window, PixelRect workArea)
    {
        const int tolerancePx = 8;
        return window.Left <= workArea.Left + tolerancePx && window.Top <= workArea.Top + tolerancePx
            && window.Right >= workArea.Right - tolerancePx && window.Bottom >= workArea.Bottom - tolerancePx;
    }

    /// <summary>A place in the middle of the screen, for a maximized group whose earlier size is not known.</summary>
    public static PixelRect GetDefaultRestoreRect(PixelRect workArea)
    {
        int marginX = workArea.Width / 6, marginY = workArea.Height / 6;
        return new PixelRect(workArea.Left + marginX, workArea.Top + marginY, workArea.Right - marginX, workArea.Bottom - marginY);
    }

    public static bool IsDropInTopZone(PixelRect targetRect, int x, int y, uint dpi, int stripGapDips = 0, int stripHeightDips = StripHeightDips)
    {
        int stripHeight = StripHeightPixels(dpi, stripHeightDips);
        int gapPx = StripGapPixels(stripGapDips, dpi);
        PixelRect dropZone = new(
            targetRect.Left,
            targetRect.Top - stripHeight - gapPx,
            targetRect.Right,
            targetRect.Top + stripHeight);
        return dropZone.Contains(x, y);
    }
}
