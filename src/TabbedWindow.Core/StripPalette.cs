namespace TabbedWindow.Core;

/// <summary>
/// Final colors for one theme in light or dark mode. The tab strip, the popups and the
/// preview in Settings all use this record, so what the user previews is what they get.
/// </summary>
public sealed record StripPalette(
    RgbColor Strip,
    RgbColor Border,
    RgbColor ActiveTab,
    RgbColor ActiveText,
    RgbColor InactiveText,
    RgbColor Accent,
    RgbColor Selection)
{
    // The seed color gives a theme its character. The strength says how much of it tints the strip.
    private readonly record struct Seed(RgbColor Color, double Strength);

    private static readonly RgbColor s_classicBlue = new(0x25, 0x63, 0xEB);

    public static StripPalette Create(TabLook look, string? accentHex, bool isLight, RgbColor? windowsAccent)
    {
        RgbColor? chosenAccent = RgbColor.TryParse(accentHex);
        Seed seed = GetSeed(look.Theme, chosenAccent, windowsAccent);
        RgbColor accent = chosenAccent ?? seed.Color;
        return isLight ? CreateLight(seed, accent) : CreateDark(seed, accent);
    }

    /// <summary>Title bar color that Windows 11 uses when an app does not choose its own.</summary>
    public static RgbColor GetDefaultTitleBar(bool isLight) => isLight ? new(243, 243, 243) : new(32, 32, 32);

    /// <summary>Changes the strip colors for styles that need more than the theme. Popups keep the original colors.</summary>
    public StripPalette ForStyle(TabStripStyle style, TabLook look, RgbColor titleBar)
    {
        StripPalette colors = look.FollowsTitleBar ? ContinueTitleBar(style, titleBar) : style == TabStripStyle.Blended ? BlendInto(Strip) : this;
        return style == TabStripStyle.Filled ? colors with { ActiveTab = colors.Accent, ActiveText = colors.Accent.GetReadableText() } : colors;
    }

    // A connected tab becomes one piece with its window. In the other styles, the whole strip does.
    private StripPalette ContinueTitleBar(TabStripStyle style, RgbColor titleBar)
    {
        if (style != TabStripStyle.Connected) { return BlendInto(titleBar); }
        RgbColor ink = titleBar.GetReadableText();
        RgbColor darker = titleBar.Mix(RgbColor.Black, ink == RgbColor.Black ? 0.09 : 0.35);
        bool canGetDarker = RgbColor.Contrast(darker, titleBar) >= 1.15;
        return BlendInto(canGetDarker ? darker : titleBar.Mix(ink, 0.12)) with
        {
            ActiveTab = titleBar,
            ActiveText = ink,
            Accent = Accent.WithContrastOn(titleBar, 3.0),
            Selection = titleBar.Mix(ink, 0.12)
        };
    }

    private StripPalette BlendInto(RgbColor background)
    {
        RgbColor ink = background.GetReadableText();
        RgbColor activeTab = background.Mix(ink, 0.09);
        return this with
        {
            Strip = background,
            Border = background.Mix(ink, 0.14),
            ActiveTab = activeTab,
            ActiveText = ink.WithContrastOn(activeTab, 4.5),
            InactiveText = ink.Mix(background, 0.3).WithContrastOn(background, 4.5),
            Accent = Accent.WithContrastOn(activeTab, 3.0),
            Selection = activeTab.Mix(ink, 0.12)
        };
    }

    private static Seed GetSeed(ColorTheme theme, RgbColor? chosenAccent, RgbColor? windowsAccent) => theme switch
    {
        ColorTheme.WindowsAccent => new(windowsAccent ?? s_classicBlue, 0.16),
        ColorTheme.Graphite => new(new(0x52, 0x52, 0x5B), 0.12),
        ColorTheme.Ocean => new(new(0x0E, 0x74, 0x90), 0.18),
        ColorTheme.Forest => new(new(0x15, 0x80, 0x3D), 0.18),
        ColorTheme.Sunset => new(new(0xC2, 0x41, 0x0C), 0.18),
        ColorTheme.Rose => new(new(0xBE, 0x18, 0x5D), 0.16),
        ColorTheme.Lavender => new(new(0x7C, 0x3A, 0xED), 0.16),
        ColorTheme.Custom => new(chosenAccent ?? s_classicBlue, 0.18),
        _ => new(s_classicBlue, 0.06)
    };

    private static StripPalette CreateLight(Seed seed, RgbColor accent)
    {
        RgbColor strip = new RgbColor(240, 241, 240).Mix(seed.Color, seed.Strength);
        RgbColor activeTab = RgbColor.White;
        RgbColor visibleAccent = accent.WithContrastOn(activeTab, 3.0);
        return new StripPalette(
            strip,
            Border: strip.Mix(RgbColor.Black, 0.12),
            activeTab,
            ActiveText: new(0x16, 0x17, 0x1C),
            InactiveText: new RgbColor(0x4A, 0x4D, 0x57).WithContrastOn(strip, 4.5),
            visibleAccent,
            Selection: activeTab.Mix(visibleAccent, 0.13));
    }

    private static StripPalette CreateDark(Seed seed, RgbColor accent)
    {
        RgbColor strip = new RgbColor(28, 29, 32).Mix(seed.Color, seed.Strength);
        RgbColor activeTab = new RgbColor(50, 51, 56).Mix(seed.Color, seed.Strength / 2);
        RgbColor visibleAccent = accent.WithContrastOn(activeTab, 3.0);
        return new StripPalette(
            strip,
            Border: strip.Mix(RgbColor.White, 0.14),
            activeTab,
            ActiveText: new(0xF7, 0xF7, 0xFB),
            InactiveText: new(0xC9, 0xCA, 0xD2),
            visibleAccent,
            Selection: activeTab.Mix(visibleAccent, 0.18));
    }
}
