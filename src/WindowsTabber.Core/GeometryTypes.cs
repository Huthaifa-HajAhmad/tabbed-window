namespace WindowsTabber.Core;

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

    public static int StripHeightPixels(uint dpi) => DpiScale.DipToPixels(StripHeightDips, dpi);

    public static StripPlacementResult ComputeDocked(PixelRect windowRect, PixelRect workArea, uint dpi)
    {
        int stripHeight = StripHeightPixels(dpi);
        int desiredStripTop = windowRect.Top - stripHeight;

        if (desiredStripTop >= workArea.Top)
        {
            PixelRect strip = new(windowRect.Left, desiredStripTop, windowRect.Right, windowRect.Top);
            return new StripPlacementResult(strip, null);
        }

        // Not enough space above the window, so clamp the strip to the top of the work area
        // and nudge the window down so the strip never overlaps the window title bar.
        int clampedTop = workArea.Top;
        int newWindowTop = clampedTop + stripHeight;
        int shiftY = newWindowTop - windowRect.Top;

        PixelRect clampedStrip = new(windowRect.Left, clampedTop, windowRect.Right, newWindowTop);
        PixelRect nudgedWindow = new(windowRect.Left, newWindowTop, windowRect.Right, windowRect.Bottom + shiftY);
        return new StripPlacementResult(clampedStrip, nudgedWindow);
    }

    public static StripPlacementResult ComputeReservedTop(PixelRect area, uint dpi)
    {
        int stripHeight = StripHeightPixels(dpi);
        int splitY = Math.Min(area.Bottom, area.Top + stripHeight);
        PixelRect strip = new(area.Left, area.Top, area.Right, splitY);
        PixelRect window = new(area.Left, splitY, area.Right, area.Bottom);
        return new StripPlacementResult(strip, window);
    }

    public static bool IsDropInTopZone(PixelRect targetRect, int x, int y, uint dpi)
    {
        int stripHeight = StripHeightPixels(dpi);
        PixelRect dropZone = new(
            targetRect.Left,
            targetRect.Top - stripHeight,
            targetRect.Right,
            targetRect.Top + stripHeight);
        return dropZone.Contains(x, y);
    }
}
