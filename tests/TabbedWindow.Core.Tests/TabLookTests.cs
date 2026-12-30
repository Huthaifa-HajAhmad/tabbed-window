using TabbedWindow.Core;
using Xunit;

namespace TabbedWindow.Core.Tests;

public sealed class TabLookTests
{
    public static TheoryData<ColorTheme, bool> EveryThemeInBothModes()
    {
        TheoryData<ColorTheme, bool> data = [];
        foreach (ColorTheme theme in Enum.GetValues<ColorTheme>())
        {
            data.Add(theme, true);
            data.Add(theme, false);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(EveryThemeInBothModes))]
    public void EveryTheme_KeepsTextReadable(ColorTheme theme, bool isLight) =>
        AssertReadable(StripPalette.Create(new TabLook(theme), null, isLight, windowsAccent: null));

    [Fact]
    public void CustomTheme_StaysReadableForAnyColorTheUserPicks()
    {
        Random rng = new(20261230);
        List<RgbColor> colors = [new(0, 0, 0), new(255, 255, 255), new(255, 255, 0), new(0, 0, 255)];
        for (int i = 0; i < 300; i++) { colors.Add(new RgbColor((byte)rng.Next(256), (byte)rng.Next(256), (byte)rng.Next(256))); }

        foreach (RgbColor color in colors)
        {
            AssertReadable(StripPalette.Create(new TabLook(ColorTheme.Custom), color.ToHex(), isLight: true, null));
            AssertReadable(StripPalette.Create(new TabLook(ColorTheme.Custom), color.ToHex(), isLight: false, null));
        }
    }

    [Fact]
    public void Themes_AreVisiblyDifferentFromEachOther()
    {
        ColorTheme[] fixedThemes = [.. Enum.GetValues<ColorTheme>().Where(t => t is not ColorTheme.WindowsAccent and not ColorTheme.Custom)];

        int distinctStrips = fixedThemes.Select(t => StripPalette.Create(new TabLook(t), null, true, null).Strip).Distinct().Count();

        Assert.Equal(fixedThemes.Length, distinctStrips);
    }

    [Fact]
    public void AccentOverride_ChangesAccentButOnlyCustomThemeTintsTheStrip()
    {
        StripPalette plain = StripPalette.Create(new TabLook(ColorTheme.Forest), null, true, null);
        StripPalette accented = StripPalette.Create(new TabLook(ColorTheme.Forest), "#BE185D", true, null);
        StripPalette custom = StripPalette.Create(new TabLook(ColorTheme.Custom), "#BE185D", true, null);

        Assert.Equal(plain.Strip, accented.Strip);
        Assert.Equal(new RgbColor(0xBE, 0x18, 0x5D), accented.Accent);
        Assert.NotEqual(StripPalette.Create(new TabLook(ColorTheme.Custom), "#15803D", true, null).Strip, custom.Strip);
    }

    [Fact]
    public void WindowsAccentTheme_FollowsTheSystemColor()
    {
        StripPalette red = StripPalette.Create(new TabLook(ColorTheme.WindowsAccent), null, true, new RgbColor(200, 20, 20));
        StripPalette green = StripPalette.Create(new TabLook(ColorTheme.WindowsAccent), null, true, new RgbColor(20, 140, 20));

        Assert.NotEqual(red.Strip, green.Strip);
        Assert.Equal(new RgbColor(200, 20, 20), red.Accent);
    }

    [Theory]
    [InlineData(ColorMode.System, true, true)]
    [InlineData(ColorMode.System, false, false)]
    [InlineData(ColorMode.Light, false, true)]
    [InlineData(ColorMode.Dark, true, false)]
    public void ColorMode_OverridesWindowsOnlyWhenAsked(ColorMode mode, bool windowsIsLight, bool expectedLight) =>
        Assert.Equal(expectedLight, new TabLook(Mode: mode).IsLight(windowsIsLight));

    [Fact]
    public void Validate_BadLookValues_AreClampedWithWarnings()
    {
        AppSettings raw = AppSettings.Default with
        {
            Look = new TabLook((ColorTheme)99, (ColorMode)99, CornerRadiusDips: 50, MaxTabWidthDips: 10, TextSizeDips: 90, CloseButton: (CloseButtonVisibility)99)
        };

        SettingsValidationResult result = AppSettingsValidator.Validate(raw);

        Assert.Equal(new TabLook(CornerRadiusDips: TabLook.MaxCornerRadiusDips, MaxTabWidthDips: TabLook.MinTabWidthDips, TextSizeDips: TabLook.MaxTextSizeDips), result.Settings.Look);
        Assert.Equal(6, result.Warnings.Count);
    }

    [Fact]
    public void Validate_SettingsWrittenBeforeThemesExisted_GetTheDefaultLookSilently()
    {
        SettingsValidationResult result = AppSettingsValidator.Validate(AppSettings.Default with { Look = null });

        Assert.Equal(new TabLook(), result.Settings.Look);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void MaxTabWidth_LimitsWideTabsButNeverHidesTabs()
    {
        OverflowLayoutResult narrow = StripOverflowLayout.ComputeWithPinned(2, 0, 0, 0, 1200, 96, tabMaxWidthDip: 160);
        OverflowLayoutResult wide = StripOverflowLayout.ComputeWithPinned(2, 0, 0, 0, 1200, 96, tabMaxWidthDip: 320);

        Assert.Equal(160f, narrow.TabWidthPx);
        Assert.Equal(320f, wide.TabWidthPx);
        Assert.Equal(2, narrow.VisibleCount);
    }

    // 4.5:1 is the WCAG AA limit for normal text, and 3:1 is the limit for interface shapes.
    private static void AssertReadable(StripPalette p)
    {
        Assert.True(RgbColor.Contrast(p.ActiveText, p.ActiveTab) >= 4.5, $"Active title: {p}");
        Assert.True(RgbColor.Contrast(p.InactiveText, p.Strip) >= 4.5, $"Inactive title: {p}");
        Assert.True(RgbColor.Contrast(p.InactiveText, p.ActiveTab) >= 4.5, $"Hint text on panel: {p}");
        Assert.True(RgbColor.Contrast(p.ActiveText, p.Selection) >= 4.5, $"Selected row: {p}");
        Assert.True(RgbColor.Contrast(p.Accent, p.ActiveTab) >= 3.0, $"Accent: {p}");
    }
}
