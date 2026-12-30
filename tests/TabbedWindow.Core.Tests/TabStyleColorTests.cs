using TabbedWindow.Core;
using Xunit;

namespace TabbedWindow.Core.Tests;

public sealed class TabStyleColorTests
{
    public static TheoryData<TabStripStyle> EveryStyle() => [.. Enum.GetValues<TabStripStyle>()];

    [Theory]
    [MemberData(nameof(EveryStyle))]
    public void EveryStyle_KeepsTabTitlesReadable_OnAnyTitleBarAndAccent(TabStripStyle style)
    {
        Random rng = new(20261230);
        foreach (ColorTheme theme in Enum.GetValues<ColorTheme>())
        {
            for (int i = 0; i < 100; i++)
            {
                RgbColor accent = RandomColor(rng), titleBar = RandomColor(rng);
                StripPalette p = StripPalette.Create(new TabLook(theme), accent.ToHex(), isLight: i % 2 == 0, null).ForStyle(style, titleBar);

                Assert.True(RgbColor.Contrast(p.ActiveText, p.ActiveTab) >= 4.5, $"Active title on {titleBar}: {p}");
                Assert.True(RgbColor.Contrast(p.InactiveText, p.Strip) >= 4.5, $"Inactive title on {titleBar}: {p}");
            }
        }
    }

    [Fact]
    public void Blended_TakesTheColorOfTheTitleBar()
    {
        RgbColor titleBar = new(12, 34, 56);

        StripPalette blended = Classic().ForStyle(TabStripStyle.Blended, titleBar);

        Assert.Equal(titleBar, blended.Strip);
        Assert.NotEqual(titleBar, blended.ActiveTab);
    }

    [Fact]
    public void Filled_PaintsTheActiveTabWithTheAccentColor()
    {
        StripPalette classic = Classic();

        Assert.Equal(classic.Accent, classic.ForStyle(TabStripStyle.Filled, RgbColor.White).ActiveTab);
    }

    [Theory]
    [InlineData(TabStripStyle.Connected)]
    [InlineData(TabStripStyle.Pill)]
    [InlineData(TabStripStyle.Underlined)]
    [InlineData(TabStripStyle.Compact)]
    [InlineData(TabStripStyle.Floating)]
    [InlineData(TabStripStyle.Outlined)]
    public void OtherStyles_KeepTheThemeColors(TabStripStyle style) =>
        Assert.Equal(Classic(), Classic().ForStyle(style, new RgbColor(1, 2, 3)));

    [Theory]
    [InlineData(TabStripStyle.Blended, false)]
    [InlineData(TabStripStyle.Floating, false)]
    [InlineData(TabStripStyle.Connected, true)]
    [InlineData(TabStripStyle.Filled, true)]
    public void GlassNeedsAStripWithItsOwnBackground(TabStripStyle style, bool expected) =>
        Assert.Equal(expected, style.HasOwnBackground());

    private static StripPalette Classic() => StripPalette.Create(new TabLook(), null, isLight: true, null);

    private static RgbColor RandomColor(Random rng) => new((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256));
}
