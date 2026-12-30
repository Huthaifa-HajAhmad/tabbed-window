using TabbedWindow.Core;
using Xunit;

namespace TabbedWindow.Core.Tests;

public sealed class IconScalerTests
{
    // Two dark and two light pixels in a checkerboard. The fourth byte of each pixel is its opacity.
    private static readonly IconBitmapData s_checkerboard = new(2, 2, [0, 0, 0, 255, 200, 200, 200, 255, 200, 200, 200, 255, 0, 0, 0, 255]);

    [Fact]
    public void Shrinking_AveragesTheCoveredPixels()
    {
        byte[] target = new byte[4];

        IconScaler.Resize(s_checkerboard, target, 1);

        Assert.Equal([100, 100, 100, 255], target);
    }

    [Fact]
    public void Enlarging_RepeatsTheNearestPixels()
    {
        byte[] target = new byte[4 * 4 * 4];

        IconScaler.Resize(s_checkerboard, target, 4);

        Assert.Equal([0, 0, 200, 200], Enumerable.Range(0, 4).Select(x => (int)target[x * 4]));
        Assert.Equal([200, 200, 0, 0], Enumerable.Range(0, 4).Select(x => (int)target[(((3 * 4) + x) * 4)]));
    }
}
