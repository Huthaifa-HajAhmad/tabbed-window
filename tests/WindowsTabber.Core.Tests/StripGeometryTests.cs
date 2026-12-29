using WindowsTabber.Core;
using Xunit;

namespace WindowsTabber.Core.Tests;

public sealed class StripGeometryTests
{
    private static readonly PixelRect WorkArea = new(0, 0, 1920, 1040);

    [Theory]
    [InlineData(96, 36)]
    [InlineData(144, 54)]
    [InlineData(192, 72)]
    public void DockAbove_AtDifferentDpi_Places36DipStripAboveWindow(uint dpi, int expectedHeight)
    {
        PixelRect windowRect = new(200, 200, 1000, 800);

        StripPlacementResult result = StripGeometry.ComputeDocked(windowRect, WorkArea, dpi);

        Assert.Equal(new PixelRect(200, 200 - expectedHeight, 1000, 200), result.StripRect);
        Assert.Null(result.NudgedWindowRect);
    }

    [Fact]
    public void DockAbove_NearWorkAreaTop_ClampsStripAndNudgesWindowDown()
    {
        PixelRect windowRect = new(100, 12, 900, 612);

        StripPlacementResult result = StripGeometry.ComputeDocked(windowRect, WorkArea, 96);

        Assert.Equal(new PixelRect(100, 0, 900, 36), result.StripRect);
        Assert.Equal(new PixelRect(100, 36, 900, 636), result.NudgedWindowRect);
    }

    [Fact]
    public void GroupMaximize_ReservesStripHeightAtWorkAreaTop()
    {
        StripPlacementResult result = StripGeometry.ComputeReservedTop(WorkArea, 144);

        Assert.Equal(new PixelRect(0, 0, 1920, 54), result.StripRect);
        Assert.Equal(new PixelRect(0, 54, 1920, 1040), result.NudgedWindowRect);
    }

    [Fact]
    public void Snap_ReservesStripHeightFromTopOfSnapRect()
    {
        PixelRect leftHalf = new(0, 0, 960, 1040);

        StripPlacementResult result = StripGeometry.ComputeReservedTop(leftHalf, 96);

        Assert.Equal(new PixelRect(0, 0, 960, 36), result.StripRect);
        Assert.Equal(new PixelRect(0, 36, 960, 1040), result.NudgedWindowRect);
    }

    [Fact]
    public void IsDropInTopZone_MatchesTopStripBandOnly()
    {
        PixelRect target = new(100, 100, 900, 700);

        Assert.True(StripGeometry.IsDropInTopZone(target, x: 300, y: 80, dpi: 96));
        Assert.True(StripGeometry.IsDropInTopZone(target, x: 300, y: 120, dpi: 96));
        Assert.False(StripGeometry.IsDropInTopZone(target, x: 300, y: 400, dpi: 96));
        Assert.False(StripGeometry.IsDropInTopZone(target, x: 50, y: 110, dpi: 96));
    }

    [Fact]
    public void DockAbove_WithStripGap_OffsetsStripByGap()
    {
        PixelRect windowRect = new(200, 200, 1000, 800);

        StripPlacementResult result = StripGeometry.ComputeDocked(windowRect, WorkArea, 96, stripGapDips: 4);

        Assert.Equal(new PixelRect(200, 160, 1000, 196), result.StripRect);
        Assert.Null(result.NudgedWindowRect);
    }

    [Fact]
    public void DockAbove_SnappedFullHeightWindow_ClampsBottomToWorkArea()
    {
        PixelRect leftHalf = new(0, 0, 960, 1040);

        StripPlacementResult result = StripGeometry.ComputeDocked(leftHalf, WorkArea, 96, stripGapDips: 4);

        Assert.Equal(new PixelRect(0, 0, 960, 36), result.StripRect);
        Assert.Equal(new PixelRect(0, 40, 960, 1040), result.NudgedWindowRect);
    }

    [Fact]
    public void GroupMaximize_WithStripGap_ReservesStripPlusGapAtTop()
    {
        StripPlacementResult result = StripGeometry.ComputeReservedTop(WorkArea, 96, stripGapDips: 4);

        Assert.Equal(new PixelRect(0, 0, 1920, 36), result.StripRect);
        Assert.Equal(new PixelRect(0, 40, 1920, 1040), result.NudgedWindowRect);
    }
}
