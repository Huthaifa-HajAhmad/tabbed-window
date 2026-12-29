using WindowsTabber.Core;
using Xunit;

namespace WindowsTabber.Core.Tests;

public sealed class StripOverflowLayoutTests
{
    [Fact]
    public void Compute_EmptyTabs_ReturnsZeroVisibleAndNoOverflow()
    {
        OverflowLayoutResult layout = StripOverflowLayout.Compute(0, -1, 0, 600, 96);

        Assert.Equal(0, layout.VisibleStart);
        Assert.Equal(0, layout.VisibleCount);
        Assert.Equal(0, layout.HiddenCount);
        Assert.False(layout.ShowOverflowButton);
    }

    [Fact]
    public void Compute_TabsFitAtMaxWidth_HidesOverflowButton()
    {
        OverflowLayoutResult layout = StripOverflowLayout.Compute(2, 0, 0, 800, 96);

        Assert.Equal(0, layout.VisibleStart);
        Assert.Equal(2, layout.VisibleCount);
        Assert.Equal(0, layout.HiddenCount);
        Assert.False(layout.ShowOverflowButton);
        Assert.Equal(StripOverflowLayout.TabMaxWidthDip, layout.TabWidthPx, 1);
    }

    [Fact]
    public void Compute_TabsShrinkDownToMinWidthBeforeOverflowing()
    {
        // 4 tabs * 120 + 2*4 pad + 3*2 gap = 494 px fits at 500 px without overflow.
        OverflowLayoutResult fits = StripOverflowLayout.Compute(4, 1, 0, 500, 96);
        Assert.False(fits.ShowOverflowButton);
        Assert.Equal(4, fits.VisibleCount);
        Assert.InRange(fits.TabWidthPx, StripOverflowLayout.TabMinWidthDip, StripOverflowLayout.TabMaxWidthDip);

        // At 460 px, 4 tabs cannot fit at 120 DIP each, so overflow button appears.
        OverflowLayoutResult overflows = StripOverflowLayout.Compute(4, 1, 0, 460, 96);
        Assert.True(overflows.ShowOverflowButton);
        Assert.True(overflows.VisibleCount < 4);
        Assert.Equal(4 - overflows.VisibleCount, overflows.HiddenCount);
    }

    [Fact]
    public void Compute_ActiveTabBeyondVisibleWindow_ShiftsMinimallyToKeepActiveVisible()
    {
        OverflowLayoutResult layout = StripOverflowLayout.Compute(6, activeIndex: 5, scrollOffset: 0, widthPx: 420, dpi: 96);

        Assert.True(layout.ShowOverflowButton);
        Assert.True(5 >= layout.VisibleStart && 5 < layout.VisibleStart + layout.VisibleCount);
        Assert.Equal(6, layout.VisibleStart + layout.VisibleCount);
        Assert.Equal(6 - layout.VisibleCount, layout.HiddenCount);
    }

    [Fact]
    public void Compute_ActiveTabBeforeScrollOffset_ShiftsLeftJustEnough()
    {
        OverflowLayoutResult layout = StripOverflowLayout.Compute(6, activeIndex: 1, scrollOffset: 3, widthPx: 420, dpi: 96);

        Assert.True(layout.ShowOverflowButton);
        Assert.Equal(1, layout.VisibleStart);
        Assert.True(1 >= layout.VisibleStart && 1 < layout.VisibleStart + layout.VisibleCount);
    }

    [Fact]
    public void Compute_AtHigherDpi_ScalesMinTabWidthAndOverflowButton()
    {
        // At 192 DPI (200%), 120 DIP = 240 px, so 3 tabs exceed 600 px.
        OverflowLayoutResult layout = StripOverflowLayout.Compute(3, 0, 0, 600, 192);

        Assert.True(layout.ShowOverflowButton);
        Assert.Equal(2, layout.VisibleCount);
        Assert.Equal(1, layout.HiddenCount);
        Assert.True(layout.TabWidthPx >= 240f);
    }
}
