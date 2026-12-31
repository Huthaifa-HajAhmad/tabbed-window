using TabbedWindow.Core;
using Xunit;

namespace TabbedWindow.Core.Tests;

public sealed class FrameMarginsTests
{
    private static readonly PixelRect s_visible = new(827, 200, 1373, 453), s_minimized = new(-32000, -32000, -31840, -31972);

    [Fact]
    public void Measure_ReturnsTheInvisibleBorder_AndAddsItToAPlace()
    {
        FrameMargins margins = Assert.NotNull(FrameMargins.Measure(new PixelRect(820, 200, 1380, 460), s_visible, 96));

        Assert.Equal(new FrameMargins(7, 0, 7, 7), margins);
        Assert.Equal(new PixelRect(93, 100, 507, 407), margins.AddTo(new PixelRect(100, 100, 500, 400)));
    }

    // While a window is being restored, one rectangle can be new and the other one still old.
    [Fact]
    public void Measure_RejectsRectanglesFromDifferentMoments()
    {
        Assert.Null(FrameMargins.Measure(s_minimized, s_visible, 96));
        Assert.Null(FrameMargins.Measure(new PixelRect(820, 200, 1380, 460), s_minimized, 96));
    }

    [Theory]
    [InlineData(96u, false)]
    [InlineData(192u, true)] // Borders grow with the display scaling.
    public void Measure_AllowsWiderBordersAtHigherScaling(uint dpi, bool isAccepted) =>
        Assert.Equal(isAccepted, FrameMargins.Measure(new PixelRect(100, 100, 1100, 1100), new PixelRect(170, 100, 1030, 1030), dpi) is not null);
}
