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
        uint dpi,
        TabStripStyle style = TabStripStyle.Pill)
    {
        int activeIndex = -1;
        int pinnedCount = 0;
        bool countingPins = true;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].IsActive) { activeIndex = i; }
            if (countingPins && items[i].IsPinned) { pinnedCount++; }
            else { countingPins = false; }
        }

        float pinW = style == TabStripStyle.Compact
            ? StripOverflowLayout.CompactPinnedTabWidthDip
            : StripOverflowLayout.PinnedTabWidthDip;
        return StripOverflowLayout.ComputeWithPinned(items.Count, pinnedCount, activeIndex, scrollOffset, widthPx, dpi, pinW);
    }

    public static PixelRect GetVisibleTabRectPixels(
        int tabIndex,
        OverflowLayoutResult overflow,
        int widthPx,
        int heightPx,
        uint dpi)
    {
        float scale = Scale(dpi);
        int pad = (int)Math.Round(OuterPaddingDip * scale);
        float gap = TabGapDip * scale;
        if (tabIndex >= 0 && tabIndex < overflow.PinnedVisibleCount)
        {
            int pLeft = (int)Math.Round(pad + (tabIndex * (overflow.PinnedTabWidthPx + gap)));
            int pRight = (int)Math.Round(pLeft + overflow.PinnedTabWidthPx);
            return new PixelRect(pLeft, pad, pRight, heightPx - pad);
        }

        int slot = tabIndex - overflow.VisibleStart;
        if (slot < 0 || slot >= overflow.VisibleCount || overflow.VisibleCount <= 0)
        {
            return new PixelRect(0, 0, 0, 0);
        }

        float unpinnedOrigin = GetUnpinnedOriginX(overflow, pad, gap, scale);
        int left = (int)Math.Round(unpinnedOrigin + (slot * (overflow.TabWidthPx + gap)));
        int right = (int)Math.Round(left + overflow.TabWidthPx);
        int maxRight = overflow.ShowOverflowButton
            ? GetOverflowButtonRectPixels(overflow, widthPx, heightPx, dpi).Left - (int)Math.Round(gap)
            : widthPx - pad;
        int clampedRight = Math.Min(maxRight, right);
        return clampedRight <= left ? new PixelRect(0, 0, 0, 0) : new PixelRect(left, pad, clampedRight, heightPx - pad);
    }

    public static float? GetPinnedDividerXPixels(OverflowLayoutResult overflow, uint dpi)
    {
        if (overflow.PinnedVisibleCount <= 0 || overflow.VisibleCount <= 0) { return null; }
        float scale = Scale(dpi);
        float pad = OuterPaddingDip * scale;
        float gap = TabGapDip * scale;
        float pinsRight = pad + (overflow.PinnedVisibleCount * overflow.PinnedTabWidthPx) + (Math.Max(0, overflow.PinnedVisibleCount - 1) * gap);
        return pinsRight + (StripOverflowLayout.PinnedDividerGapDip * scale * 0.5f);
    }

    public static PixelRect GetOverflowButtonRectPixels(
        OverflowLayoutResult overflow,
        int widthPx,
        int heightPx,
        uint dpi)
    {
        if (!overflow.ShowOverflowButton) { return new PixelRect(0, 0, 0, 0); }
        float scale = Scale(dpi);
        int pad = (int)Math.Round(OuterPaddingDip * scale);
        int btnW = (int)Math.Round(StripOverflowLayout.OverflowButtonWidthDip * scale);
        int right = widthPx - pad;
        return new PixelRect(Math.Max(pad, right - btnW), pad, right, heightPx - pad);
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

    public static int ComputeInsertIndex(int xPx, OverflowLayoutResult overflow, int totalCount, uint dpi, bool draggingPinned = false, int pinnedCount = 0)
    {
        if (totalCount <= 0) { return 0; }
        float scale = Scale(dpi);
        float pad = OuterPaddingDip * scale;
        float gap = TabGapDip * scale;
        if (draggingPinned)
        {
            float pinStep = Math.Max(1f, overflow.PinnedTabWidthPx + gap);
            int pSlot = (int)Math.Round((xPx - pad) / pinStep);
            return Math.Clamp(pSlot, 0, Math.Max(0, pinnedCount));
        }

        if (overflow.VisibleCount <= 0) { return pinnedCount; }
        float origin = GetUnpinnedOriginX(overflow, pad, gap, scale);
        float step = Math.Max(1f, overflow.TabWidthPx + gap);
        int relativeSlot = (int)Math.Round((xPx - origin) / step);
        return Math.Clamp(overflow.VisibleStart + relativeSlot, pinnedCount, totalCount);
    }

    public static float GetInsertLineXPixels(int insertIndex, OverflowLayoutResult overflow, int widthPx, uint dpi)
    {
        float scale = Scale(dpi);
        float pad = OuterPaddingDip * scale;
        float gap = TabGapDip * scale;
        if (insertIndex < overflow.PinnedVisibleCount)
        {
            float px = pad + (insertIndex * (overflow.PinnedTabWidthPx + gap)) - (gap * 0.5f);
            return Math.Clamp(px, pad, widthPx - pad);
        }

        float origin = GetUnpinnedOriginX(overflow, pad, gap, scale);
        int clampedSlot = Math.Clamp(insertIndex - overflow.VisibleStart, 0, overflow.VisibleCount);
        float x = origin + (clampedSlot * (overflow.TabWidthPx + gap)) - (gap * 0.5f);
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

        for (int i = 0; i < overflow.PinnedVisibleCount; i++)
        {
            PixelRect pin = GetVisibleTabRectPixels(i, overflow, widthPx, heightPx, dpi);
            if (pin.Contains(xPx, yPx)) { return new StripHitResult(i, false, false, false); }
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

    private static float GetUnpinnedOriginX(OverflowLayoutResult overflow, float pad, float gap, float scale)
    {
        if (overflow.PinnedVisibleCount <= 0) { return pad; }
        float pins = (overflow.PinnedVisibleCount * overflow.PinnedTabWidthPx) + (Math.Max(0, overflow.PinnedVisibleCount - 1) * gap);
        return pad + pins + (StripOverflowLayout.PinnedDividerGapDip * scale);
    }

    private static float Scale(uint dpi) => (dpi == 0 ? DpiScale.BaselineDpi : dpi) / (float)DpiScale.BaselineDpi;
}
