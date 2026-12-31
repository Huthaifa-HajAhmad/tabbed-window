namespace TabbedWindow.Core;

/// <summary>The invisible border that Windows adds around the visible part of a window, in pixels.</summary>
public readonly record struct FrameMargins(int Left, int Top, int Right, int Bottom)
{
    // Normal borders are about 8 DIPs wide (a DIP is one pixel at 100% scaling).
    private const int WidestBorderDips = 64;

    /// <summary>
    /// Returns null when the two rectangles do not belong together. This happens while a window is being restored:
    /// one of them is already new, and the other one still has the place far off the screen that Windows gives to minimized windows.
    /// </summary>
    public static FrameMargins? Measure(PixelRect outer, PixelRect visible, uint dpi)
    {
        FrameMargins margins = new(visible.Left - outer.Left, visible.Top - outer.Top, outer.Right - visible.Right, outer.Bottom - visible.Bottom);
        int widest = DpiScale.DipToPixels(WidestBorderDips, dpi);
        bool isPossible = Math.Abs(margins.Left) <= widest && Math.Abs(margins.Top) <= widest && Math.Abs(margins.Right) <= widest && Math.Abs(margins.Bottom) <= widest;
        return isPossible ? margins : null;
    }

    public PixelRect AddTo(PixelRect visible) =>
        new(visible.Left - Left, visible.Top - Top, visible.Right + Right, visible.Bottom + Bottom);
}
