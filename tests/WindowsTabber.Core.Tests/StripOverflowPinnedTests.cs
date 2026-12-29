using WindowsTabber.Core;
using Xunit;

namespace WindowsTabber.Core.Tests;

public sealed class StripOverflowPinnedTests
{
    [Fact]
    public void ComputeWithPinned_ReservesCompactPinnedSlotsAndFitsUnpinnedWithoutOverflow()
    {
        // 2 pinned * 36 + 2 unpinned * 120 + gaps + pads fits inside 600 px.
        OverflowLayoutResult layout = StripOverflowLayout.ComputeWithPinned(
            tabCount: 4, pinnedCount: 2, activeIndex: 2, scrollOffset: 0, widthPx: 600, dpi: 96);

        Assert.Equal(2, layout.PinnedVisibleCount);
        Assert.Equal(36f, layout.PinnedTabWidthPx, 1);
        Assert.Equal(2, layout.VisibleStart);
        Assert.Equal(2, layout.VisibleCount);
        Assert.Equal(0, layout.HiddenCount);
        Assert.False(layout.ShowOverflowButton);
        Assert.InRange(layout.TabWidthPx, StripOverflowLayout.TabMinWidthDip, StripOverflowLayout.TabMaxWidthDip);
    }

    [Fact]
    public void ComputeWithPinned_OverflowsOnlyUnpinnedTabsAndKeepsActiveUnpinnedVisible()
    {
        OverflowLayoutResult layout = StripOverflowLayout.ComputeWithPinned(
            tabCount: 6, pinnedCount: 2, activeIndex: 5, scrollOffset: 2, widthPx: 460, dpi: 96);

        Assert.Equal(2, layout.PinnedVisibleCount);
        Assert.True(layout.ShowOverflowButton);
        Assert.True(layout.VisibleStart >= 2);
        Assert.True(5 >= layout.VisibleStart && 5 < layout.VisibleStart + layout.VisibleCount);
        Assert.Equal(4 - layout.VisibleCount, layout.HiddenCount);
    }

    [Fact]
    public void ComputeWithPinned_AllTabsPinnedAndNarrowWidth_DegradesToOverflowCleanly()
    {
        OverflowLayoutResult layout = StripOverflowLayout.ComputeWithPinned(
            tabCount: 6, pinnedCount: 6, activeIndex: 5, scrollOffset: 0, widthPx: 180, dpi: 96);

        Assert.True(layout.ShowOverflowButton);
        Assert.True(layout.PinnedVisibleCount < 6);
        Assert.True(layout.HiddenCount >= 1);
        Assert.Equal(0, layout.VisibleCount);
    }

    [Fact]
    public void ComputeWithPinned_ActivePinnedTab_RemainsInVisibleRange()
    {
        OverflowLayoutResult layout = StripOverflowLayout.ComputeWithPinned(
            tabCount: 5, pinnedCount: 2, activeIndex: 0, scrollOffset: 3, widthPx: 460, dpi: 96);

        Assert.Equal(2, layout.PinnedVisibleCount);
        Assert.True(layout.VisibleStart >= 2);
    }

    [Fact]
    public void ComputeWithPinned_PinnedTabsNearlyFillStrip_FoldsExcessPinsSoUnpinnedNeverOverlap()
    {
        // 4 pinned tabs (~150 px) inside a 220 px strip leave less than 120 px + overflow button for unpinned tabs.
        OverflowLayoutResult layout = StripOverflowLayout.ComputeWithPinned(
            tabCount: 6, pinnedCount: 4, activeIndex: 4, scrollOffset: 0, widthPx: 220, dpi: 96);

        Assert.True(layout.ShowOverflowButton);
        Assert.True(layout.PinnedVisibleCount < 4);
        Assert.True(layout.TabWidthPx >= 0f);
        float usedPins = (layout.PinnedVisibleCount * layout.PinnedTabWidthPx) + (Math.Max(0, layout.PinnedVisibleCount - 1) * StripOverflowLayout.TabGapDip);
        float unpinnedNeed = layout.VisibleCount > 0
            ? StripOverflowLayout.PinnedDividerGapDip + (layout.VisibleCount * layout.TabWidthPx) + (Math.Max(0, layout.VisibleCount - 1) * StripOverflowLayout.TabGapDip)
            : 0f;
        Assert.True(usedPins + unpinnedNeed + StripOverflowLayout.OverflowButtonWidthDip <= 220f);
    }
}
