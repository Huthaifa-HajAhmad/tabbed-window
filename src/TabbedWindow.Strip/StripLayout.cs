using TabbedWindow.Core;

namespace TabbedWindow.Strip;

internal readonly record struct StripHitResult(
    int TabIndex,
    bool IsCloseButton = false,
    bool IsOverflowButton = false,
    bool IsAddButton = false,
    bool IsEmptySpace = false)
{
    public static StripHitResult Nothing { get; } = new(-1);
}

/// <summary>
/// Pure DIP-to-pixel layout and hit-testing helpers built on <see cref="StripOverflowLayout"/>.
/// Maps between logical tab indices and visible tab slots without mutating tab order.
/// </summary>
internal static class StripLayout
{
    public const float CloseButtonSizeDip = 24f;
    public const float CloseButtonInsetDip = 4f;

    public static OverflowLayoutResult ComputeOverflow(
        IReadOnlyList<TabStripItem> items,
        int scrollOffset,
        StripMetrics m)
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

        float pinW = m.Style == TabStripStyle.Compact
            ? StripOverflowLayout.CompactPinnedTabWidthDip
            : StripOverflowLayout.PinnedTabWidthDip;
        return StripOverflowLayout.ComputeWithPinned(items.Count, pinnedCount, activeIndex, scrollOffset, m.TabAreaPx, m.Dpi, pinW, m.Look.MaxTabWidthDips);
    }

    public static PixelRect GetVisibleTabRectPixels(int tabIndex, OverflowLayoutResult overflow, StripMetrics m)
    {
        int pad = m.PadPx;
        float gap = m.Gap;
        if (tabIndex >= 0 && tabIndex < overflow.PinnedVisibleCount)
        {
            int pLeft = (int)Math.Round(pad + (tabIndex * (overflow.PinnedTabWidthPx + gap)));
            int pRight = (int)Math.Round(pLeft + overflow.PinnedTabWidthPx);
            return new PixelRect(pLeft, pad, pRight, m.TabBottomPx);
        }

        int slot = tabIndex - overflow.VisibleStart;
        if (slot < 0 || slot >= overflow.VisibleCount || overflow.VisibleCount <= 0)
        {
            return new PixelRect(0, 0, 0, 0);
        }

        float unpinnedOrigin = GetUnpinnedOriginX(overflow, m);
        int left = (int)Math.Round(unpinnedOrigin + (slot * (overflow.TabWidthPx + gap)));
        int right = (int)Math.Round(left + overflow.TabWidthPx);
        int maxRight = overflow.ShowOverflowButton
            ? GetOverflowButtonRectPixels(overflow, m).Left - (int)Math.Round(gap)
            : m.TabAreaPx - pad;
        int clampedRight = Math.Min(maxRight, right);
        return clampedRight <= left ? new PixelRect(0, 0, 0, 0) : new PixelRect(left, pad, clampedRight, m.TabBottomPx);
    }

    public static float? GetPinnedDividerXPixels(OverflowLayoutResult overflow, StripMetrics m)
    {
        if (overflow.PinnedVisibleCount <= 0 || overflow.VisibleCount <= 0) { return null; }
        float pinsRight = m.Pad + (overflow.PinnedVisibleCount * overflow.PinnedTabWidthPx) + (Math.Max(0, overflow.PinnedVisibleCount - 1) * m.Gap);
        return pinsRight + (StripOverflowLayout.PinnedDividerGapDip * m.Scale * 0.5f);
    }

    public static PixelRect GetOverflowButtonRectPixels(OverflowLayoutResult overflow, StripMetrics m)
    {
        if (!overflow.ShowOverflowButton) { return new PixelRect(0, 0, 0, 0); }
        int pad = m.PadPx;
        int btnW = (int)Math.Round(StripOverflowLayout.OverflowButtonWidthDip * m.Scale);
        int right = m.TabAreaPx - pad;
        return new PixelRect(Math.Max(pad, right - btnW), pad, right, m.HeightPx - pad);
    }

    /// <summary>The add button follows the last tab, or the overflow button when not all tabs fit.</summary>
    public static PixelRect GetAddButtonRectPixels(OverflowLayoutResult overflow, StripMetrics m)
    {
        if (!m.ShowsAddButton) { return default; }
        int lastTab = overflow.VisibleCount > 0 ? overflow.VisibleStart + overflow.VisibleCount - 1 : overflow.PinnedVisibleCount - 1;
        int previousRight = overflow.ShowOverflowButton ? GetOverflowButtonRectPixels(overflow, m).Right : GetVisibleTabRectPixels(lastTab, overflow, m).Right;
        int left = Math.Max(m.PadPx, previousRight + (int)Math.Round(m.Gap));
        int right = Math.Min(m.WidthPx - m.PadPx, left + (int)Math.Round(StripOverflowLayout.AddButtonWidthDip * m.Scale));
        return new PixelRect(left, m.PadPx, right, m.HeightPx - m.PadPx);
    }

    public static PixelRect GetCloseRectPixels(PixelRect tab, StripMetrics m)
    {
        if (tab.IsEmpty) { return tab; }
        int size = (int)Math.Round(CloseButtonSizeDip * m.Scale);
        int inset = (int)Math.Round(CloseButtonInsetDip * m.Scale);
        int left = Math.Max(tab.Left, tab.Right - size - inset);
        int top = tab.Top + ((tab.Height - size) / 2);
        return new PixelRect(left, top, left + size, top + size);
    }

    public static int ComputeInsertIndex(int xPx, OverflowLayoutResult overflow, int totalCount, StripMetrics m, bool draggingPinned = false, int pinnedCount = 0)
    {
        if (totalCount <= 0) { return 0; }
        float pad = m.Pad;
        float gap = m.Gap;
        if (draggingPinned)
        {
            float pinStep = Math.Max(1f, overflow.PinnedTabWidthPx + gap);
            int pSlot = (int)Math.Round((xPx - pad) / pinStep);
            return Math.Clamp(pSlot, 0, Math.Max(0, pinnedCount));
        }

        if (overflow.VisibleCount <= 0) { return pinnedCount; }
        float origin = GetUnpinnedOriginX(overflow, m);
        float step = Math.Max(1f, overflow.TabWidthPx + gap);
        int relativeSlot = (int)Math.Round((xPx - origin) / step);
        return Math.Clamp(overflow.VisibleStart + relativeSlot, pinnedCount, totalCount);
    }

    public static float GetInsertLineXPixels(int insertIndex, OverflowLayoutResult overflow, StripMetrics m)
    {
        float pad = m.Pad;
        float gap = m.Gap;
        if (insertIndex < overflow.PinnedVisibleCount)
        {
            float px = pad + (insertIndex * (overflow.PinnedTabWidthPx + gap)) - (gap * 0.5f);
            return Math.Clamp(px, pad, m.TabAreaPx - pad);
        }

        float origin = GetUnpinnedOriginX(overflow, m);
        int clampedSlot = Math.Clamp(insertIndex - overflow.VisibleStart, 0, overflow.VisibleCount);
        float x = origin + (clampedSlot * (overflow.TabWidthPx + gap)) - (gap * 0.5f);
        return Math.Clamp(x, pad, m.TabAreaPx - pad);
    }

    /// <summary>A tab-sized place that starts at the insertion line and stays inside the strip.</summary>
    public static PixelRect GetDropSlotRectPixels(int insertIndex, OverflowLayoutResult overflow, StripMetrics m)
    {
        int right = m.WidthPx - m.PadPx;
        int width = Math.Min((int)Math.Round(Math.Max(StripOverflowLayout.TabMinWidthDip * m.Scale, overflow.TabWidthPx)), right - m.PadPx);
        int left = Math.Clamp((int)Math.Round(GetInsertLineXPixels(insertIndex, overflow, m)), m.PadPx, right - width);
        return new PixelRect(left, m.PadPx, left + width, m.HeightPx - m.PadPx);
    }

    public static StripHitResult HitTest(int xPx, int yPx, OverflowLayoutResult overflow, StripMetrics m)
    {
        if (yPx < 0 || yPx >= m.HeightPx || xPx < 0 || xPx >= m.WidthPx)
        {
            return StripHitResult.Nothing;
        }

        if (overflow.ShowOverflowButton && GetOverflowButtonRectPixels(overflow, m).Contains(xPx, yPx))
        {
            return new StripHitResult(-1, IsOverflowButton: true);
        }

        if (GetAddButtonRectPixels(overflow, m).Contains(xPx, yPx)) { return new StripHitResult(-1, IsAddButton: true); }

        for (int i = 0; i < overflow.PinnedVisibleCount; i++)
        {
            PixelRect pin = GetVisibleTabRectPixels(i, overflow, m);
            if (pin.Contains(xPx, yPx)) { return new StripHitResult(i); }
        }

        for (int i = 0; i < overflow.VisibleCount; i++)
        {
            int tabIndex = overflow.VisibleStart + i;
            PixelRect tab = GetVisibleTabRectPixels(tabIndex, overflow, m);
            if (!tab.Contains(xPx, yPx)) { continue; }
            PixelRect close = GetCloseRectPixels(tab, m);
            return new StripHitResult(tabIndex, close.Contains(xPx, yPx));
        }

        return new StripHitResult(-1, IsEmptySpace: true);
    }

    private static float GetUnpinnedOriginX(OverflowLayoutResult overflow, StripMetrics m)
    {
        if (overflow.PinnedVisibleCount <= 0) { return m.Pad; }
        float pins = (overflow.PinnedVisibleCount * overflow.PinnedTabWidthPx) + (Math.Max(0, overflow.PinnedVisibleCount - 1) * m.Gap);
        return m.Pad + pins + (StripOverflowLayout.PinnedDividerGapDip * m.Scale);
    }
}
