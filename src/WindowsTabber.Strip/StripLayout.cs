using WindowsTabber.Core;

namespace WindowsTabber.Strip;

internal readonly record struct StripHitResult(
    int TabIndex,
    bool IsCloseButton,
    bool IsOverflowButton,
    bool IsEmptySpace);

/// <summary>
/// Pure DIP-to-pixel layout and hit-testing helpers built on <see cref="StripOverflowLayout"/>.
/// Maps between logical tab indices and visible tab slots without mutating tab order.
/// </summary>
internal static class StripLayout
{
    public const float OuterPaddingDip = StripOverflowLayout.OuterPaddingDip;
    public const float TabGapDip = StripOverflowLayout.TabGapDip;
    public const float CloseButtonSizeDip = 24f;
    public const float CloseButtonInsetDip = 4f;
    public const float PillCornerRadiusDip = 4f;
    public const float AppIconSizeDip = 16f;

    public static OverflowLayoutResult ComputeOverflow(
        IReadOnlyList<TabStripItem> items,
        int scrollOffset,
        int widthPx,
        uint dpi)
    {
        int activeIndex = -1;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].IsActive) { activeIndex = i; break; }
        }

        return StripOverflowLayout.Compute(items.Count, activeIndex, scrollOffset, widthPx, dpi);
    }

    public static PixelRect GetVisibleTabRectPixels(
        int tabIndex,
        OverflowLayoutResult overflow,
        int widthPx,
        int heightPx,
        uint dpi)
    {
        int slot = tabIndex - overflow.VisibleStart;
        if (slot < 0 || slot >= overflow.VisibleCount || overflow.VisibleCount <= 0)
        {
            return new PixelRect(0, 0, 0, 0);
        }

        float scale = Scale(dpi);
        float pad = OuterPaddingDip * scale;
        float gap = TabGapDip * scale;
        int left = (int)Math.Round(pad + (slot * (overflow.TabWidthPx + gap)));
        int right = (int)Math.Round(left + overflow.TabWidthPx);
        int maxRight = overflow.ShowOverflowButton
            ? GetOverflowButtonRectPixels(overflow, widthPx, heightPx, dpi).Left - (int)Math.Round(gap)
            : widthPx - (int)Math.Round(pad);
        return new PixelRect(left, (int)Math.Round(pad), Math.Min(maxRight, right), heightPx - (int)Math.Round(pad));
    }

    public static PixelRect GetOverflowButtonRectPixels(
        OverflowLayoutResult overflow,
        int widthPx,
        int heightPx,
        uint dpi)
    {
        if (!overflow.ShowOverflowButton)
        {
            return new PixelRect(0, 0, 0, 0);
        }

        float scale = Scale(dpi);
        int pad = (int)Math.Round(OuterPaddingDip * scale);
        int btnW = (int)Math.Round(StripOverflowLayout.OverflowButtonWidthDip * scale);
        int right = widthPx - pad;
        int left = Math.Max(pad, right - btnW);
        return new PixelRect(left, pad, right, heightPx - pad);
    }

    public static PixelRect GetCloseRectPixels(PixelRect tab, uint dpi)
    {
        if (tab.IsEmpty) { return tab; }
        float scale = Scale(dpi);
        int size = (int)Math.Round(CloseButtonSizeDip * scale);
        int inset = (int)Math.Round(CloseButtonInsetDip * scale);
        int left = Math.Max(tab.Left, tab.Right - size - inset);
        int top = tab.Top + ((tab.Height - size) / 2);
        return new PixelRect(left, top, left + size, top + size);
    }

    public static int ComputeInsertIndex(int xPx, OverflowLayoutResult overflow, int totalCount, uint dpi)
    {
        if (totalCount <= 0 || overflow.VisibleCount <= 0) { return 0; }
        float scale = Scale(dpi);
        float pad = OuterPaddingDip * scale;
        float step = overflow.TabWidthPx + (TabGapDip * scale);
        int relativeSlot = (int)Math.Round((xPx - pad) / Math.Max(1f, step));
        return Math.Clamp(overflow.VisibleStart + relativeSlot, 0, totalCount);
    }

    public static float GetInsertLineXPixels(int insertIndex, OverflowLayoutResult overflow, int widthPx, uint dpi)
    {
        float scale = Scale(dpi);
        float pad = OuterPaddingDip * scale;
        float gap = TabGapDip * scale;
        int clampedSlot = Math.Clamp(insertIndex - overflow.VisibleStart, 0, overflow.VisibleCount);
        float x = pad + (clampedSlot * (overflow.TabWidthPx + gap)) - (gap * 0.5f);
        return Math.Clamp(x, pad, widthPx - pad);
    }

    public static StripHitResult HitTest(int xPx, int yPx, OverflowLayoutResult overflow, int widthPx, int heightPx, uint dpi)
    {
        if (yPx < 0 || yPx >= heightPx || xPx < 0 || xPx >= widthPx)
        {
            return new StripHitResult(-1, false, false, false);
        }

        if (overflow.ShowOverflowButton && GetOverflowButtonRectPixels(overflow, widthPx, heightPx, dpi).Contains(xPx, yPx))
        {
            return new StripHitResult(-1, false, true, false);
        }

        for (int i = 0; i < overflow.VisibleCount; i++)
        {
            int tabIndex = overflow.VisibleStart + i;
            PixelRect tab = GetVisibleTabRectPixels(tabIndex, overflow, widthPx, heightPx, dpi);
            if (!tab.Contains(xPx, yPx)) { continue; }
            PixelRect close = GetCloseRectPixels(tab, dpi);
            return new StripHitResult(tabIndex, close.Contains(xPx, yPx), false, false);
        }

        return new StripHitResult(-1, false, false, true);
    }

    private static float Scale(uint dpi) => (dpi == 0 ? DpiScale.BaselineDpi : dpi) / (float)DpiScale.BaselineDpi;
}
