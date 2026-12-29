namespace WindowsTabber.Core;

public readonly record struct OverflowLayoutResult(
    int VisibleStart,
    int VisibleCount,
    int HiddenCount,
    float TabWidthPx,
    bool ShowOverflowButton);

/// <summary>
/// Pure DIP-aware tab layout math ensuring tabs stay readable (>= 120 DIP wide),
/// the active tab is always visible, and an overflow button appears only when tabs do not fit.
/// </summary>
public static class StripOverflowLayout
{
    public const float OuterPaddingDip = 4f;
    public const float TabMinWidthDip = 120f;
    public const float TabMaxWidthDip = 228f;
    public const float TabGapDip = 2f;
    public const float OverflowButtonWidthDip = 32f;

    public static OverflowLayoutResult Compute(
        int tabCount,
        int activeIndex,
        int scrollOffset,
        int widthPx,
        uint dpi)
    {
        if (tabCount <= 0)
        {
            return new OverflowLayoutResult(0, 0, 0, 0f, false);
        }

        float scale = (dpi == 0 ? DpiScale.BaselineDpi : dpi) / (float)DpiScale.BaselineDpi;
        float pad = OuterPaddingDip * scale;
        float gap = TabGapDip * scale;
        float minW = TabMinWidthDip * scale;
        float maxW = TabMaxWidthDip * scale;

        float totalAvailable = Math.Max(1f, widthPx - (pad * 2f));
        float requiredNoOverflow = (tabCount * minW) + (Math.Max(0, tabCount - 1) * gap);
        if (requiredNoOverflow <= totalAvailable + 0.01f)
        {
            float usable = Math.Max(1f, totalAvailable - (Math.Max(0, tabCount - 1) * gap));
            float width = Math.Clamp(usable / tabCount, minW, maxW);
            return new OverflowLayoutResult(0, tabCount, 0, width, false);
        }

        float overflowReserve = (OverflowButtonWidthDip + TabGapDip) * scale;
        float usableWithOverflow = Math.Max(minW, totalAvailable - overflowReserve);
        int visibleCount = Math.Max(1, (int)Math.Floor((usableWithOverflow + gap) / (minW + gap)));
        visibleCount = Math.Min(visibleCount, tabCount);

        float tabUsable = Math.Max(1f, usableWithOverflow - (Math.Max(0, visibleCount - 1) * gap));
        float tabWidth = Math.Clamp(tabUsable / visibleCount, minW, maxW);
        int maxStart = Math.Max(0, tabCount - visibleCount);
        int start = Math.Clamp(scrollOffset, 0, maxStart);

        if (activeIndex >= 0 && activeIndex < tabCount)
        {
            if (activeIndex < start) { start = activeIndex; }
            else if (activeIndex >= start + visibleCount) { start = activeIndex - visibleCount + 1; }
            start = Math.Clamp(start, 0, maxStart);
        }

        return new OverflowLayoutResult(start, visibleCount, tabCount - visibleCount, tabWidth, true);
    }
}
