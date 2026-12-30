namespace TabbedWindow.Core;

public readonly record struct OverflowLayoutResult(
    int VisibleStart,
    int VisibleCount,
    int HiddenCount,
    float TabWidthPx,
    bool ShowOverflowButton,
    int PinnedVisibleCount = 0,
    float PinnedTabWidthPx = 0f);

/// <summary>
/// Pure DIP-aware tab layout math ensuring compact pinned tabs stay on the left, unpinned tabs
/// stay readable (>= 120 DIP wide), the active tab is always visible, and an overflow button
/// appears only when tabs do not fit.
/// </summary>
public static class StripOverflowLayout
{
    public const float OuterPaddingDip = 4f;
    public const float TabMinWidthDip = 120f;
    public const float TabMaxWidthDip = 228f;
    public const float TabGapDip = 2f;
    public const float OverflowButtonWidthDip = 32f;
    public const float AddButtonWidthDip = 28f;
    public const float AddButtonMinStripWidthDip = 240f;
    public const float PinnedTabWidthDip = 36f;
    public const float CompactPinnedTabWidthDip = 32f;
    public const float PinnedDividerGapDip = 6f;

    public static OverflowLayoutResult Compute(
        int tabCount,
        int activeIndex,
        int scrollOffset,
        int widthPx,
        uint dpi) =>
        ComputeWithPinned(tabCount, pinnedCount: 0, activeIndex, scrollOffset, widthPx, dpi, PinnedTabWidthDip);

    public static OverflowLayoutResult ComputeWithPinned(
        int tabCount,
        int pinnedCount,
        int activeIndex,
        int scrollOffset,
        int widthPx,
        uint dpi,
        float pinnedWidthDip = PinnedTabWidthDip,
        float tabMaxWidthDip = TabMaxWidthDip)
    {
        if (tabCount <= 0) { return new OverflowLayoutResult(0, 0, 0, 0f, false); }

        float scale = (dpi == 0 ? DpiScale.BaselineDpi : dpi) / (float)DpiScale.BaselineDpi;
        float pad = OuterPaddingDip * scale;
        float gap = TabGapDip * scale;
        float pinW = Math.Max(20f * scale, pinnedWidthDip * scale);
        int clampedPinned = Math.Clamp(pinnedCount, 0, tabCount);
        int unpinnedCount = tabCount - clampedPinned;
        float totalAvailable = Math.Max(1f, widthPx - (pad * 2f));
        float overflowReserve = (OverflowButtonWidthDip + TabGapDip) * scale;

        float pinnedRequired = clampedPinned > 0
            ? (clampedPinned * pinW) + (Math.Max(0, clampedPinned - 1) * gap)
            : 0f;
        float divider = clampedPinned > 0 && unpinnedCount > 0 ? PinnedDividerGapDip * scale : 0f;

        if (pinnedRequired > totalAvailable + 0.01f)
        {
            float usablePins = Math.Max(pinW, totalAvailable - overflowReserve);
            int fitPins = Math.Clamp((int)Math.Floor((usablePins + gap) / (pinW + gap)), 1, clampedPinned);
            return new OverflowLayoutResult(clampedPinned, 0, tabCount - fitPins, 0f, true, fitPins, pinW);
        }

        if (unpinnedCount == 0)
        {
            return new OverflowLayoutResult(clampedPinned, 0, 0, 0f, false, clampedPinned, pinW);
        }

        float remaining = totalAvailable - pinnedRequired - divider;
        float minW = TabMinWidthDip * scale;
        float minUnpinnedNeed = unpinnedCount == 1 ? minW : minW + overflowReserve;
        if (remaining < minUnpinnedNeed - 0.01f)
        {
            float pinBudget = totalAvailable - overflowReserve - minW - (clampedPinned > 0 ? divider : 0f);
            int fitPins = pinBudget >= pinW
                ? Math.Clamp((int)Math.Floor((pinBudget + gap) / (pinW + gap)), 0, Math.Max(0, clampedPinned - 1))
                : 0;
            float usedPinWidth = fitPins > 0 ? (fitPins * pinW) + (Math.Max(0, fitPins - 1) * gap) : 0f;
            float divForFit = fitPins > 0 ? divider : 0f;
            float unpinnedBudget = totalAvailable - overflowReserve - usedPinWidth - divForFit;
            if (unpinnedBudget < minW - 0.01f)
            {
                int pinsOnly = Math.Clamp((int)Math.Floor((Math.Max(pinW, totalAvailable - overflowReserve) + gap) / (pinW + gap)), 1, clampedPinned);
                return new OverflowLayoutResult(clampedPinned, 0, tabCount - pinsOnly, 0f, true, pinsOnly, pinW);
            }

            int start = Math.Clamp(activeIndex >= clampedPinned ? activeIndex : clampedPinned, clampedPinned, clampedPinned + unpinnedCount - 1);
            float tabW = Math.Clamp(unpinnedBudget, minW, tabMaxWidthDip * scale);
            return new OverflowLayoutResult(start, 1, (clampedPinned - fitPins) + (unpinnedCount - 1), tabW, true, fitPins, pinW);
        }

        return ComputeUnpinnedSection(clampedPinned, unpinnedCount, activeIndex, scrollOffset, remaining, scale, gap, pinW, overflowReserve, tabMaxWidthDip * scale);
    }

    private static OverflowLayoutResult ComputeUnpinnedSection(
        int pinnedCount,
        int unpinnedCount,
        int activeIndex,
        int scrollOffset,
        float availableForUnpinned,
        float scale,
        float gap,
        float pinW,
        float overflowReserve,
        float maxW)
    {
        float minW = TabMinWidthDip * scale;
        float requiredNoOverflow = (unpinnedCount * minW) + (Math.Max(0, unpinnedCount - 1) * gap);
        if (requiredNoOverflow <= availableForUnpinned + 0.01f)
        {
            float usable = Math.Max(1f, availableForUnpinned - (Math.Max(0, unpinnedCount - 1) * gap));
            float width = Math.Clamp(usable / unpinnedCount, minW, maxW);
            return new OverflowLayoutResult(pinnedCount, unpinnedCount, 0, width, false, pinnedCount, pinW);
        }

        float usableWithOverflow = Math.Max(minW, availableForUnpinned - overflowReserve);
        int visibleCount = Math.Clamp((int)Math.Floor((usableWithOverflow + gap) / (minW + gap)), 1, unpinnedCount);
        float tabUsable = Math.Max(1f, usableWithOverflow - (Math.Max(0, visibleCount - 1) * gap));
        float tabWidth = Math.Clamp(tabUsable / visibleCount, minW, maxW);

        int maxStart = pinnedCount + Math.Max(0, unpinnedCount - visibleCount);
        int start = Math.Clamp(scrollOffset, pinnedCount, maxStart);
        if (activeIndex >= pinnedCount && activeIndex < pinnedCount + unpinnedCount)
        {
            if (activeIndex < start) { start = activeIndex; }
            else if (activeIndex >= start + visibleCount) { start = activeIndex - visibleCount + 1; }
            start = Math.Clamp(start, pinnedCount, maxStart);
        }

        return new OverflowLayoutResult(start, visibleCount, unpinnedCount - visibleCount, tabWidth, true, pinnedCount, pinW);
    }
}
