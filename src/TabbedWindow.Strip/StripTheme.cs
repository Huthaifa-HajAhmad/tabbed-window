using Microsoft.Win32;
using Windows.UI;
using Windows.Win32;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;
using TabbedWindow.Core;

namespace TabbedWindow.Strip;

/// <summary>
/// Cached Windows 11 appearance settings and high-contrast-safe colors for the tab strip.
/// Queries real system colors under High Contrast and refreshes on theme/system-color changes.
/// </summary>
internal sealed unsafe class StripTheme
{
    public bool IsLight { get; private set; } = true;
    public bool IsHighContrast { get; private set; }
    public bool IsTransparencyEnabled { get; private set; } = true;
    public bool AreAnimationsEnabled { get; private set; } = true;
    public StripVisualOptions Options { get; private set; } = StripVisualOptions.Default;
    public StripPalette Palette { get; private set; } = StripPalette.Create(new TabLook(), null, isLight: true, windowsAccent: null);
    /// <summary>The theme colors adjusted for the tab style. Popups use <see cref="Palette"/> instead.</summary>
    public StripPalette StripColors { get; private set; } = StripPalette.Create(new TabLook(), null, isLight: true, windowsAccent: null);
    /// <summary>Real title bar color of the active window, once it is known. Only the theme Classic uses it.</summary>
    public RgbColor? TitleBarColor { get; set; }
    /// <summary>True for popups that open directly on the strip. They continue the title bar color when the strip does.</summary>
    public bool MatchesStrip { get; init; }
    private StripPalette Panel { get; set; } = StripPalette.Create(new TabLook(), null, isLight: true, windowsAccent: null);
    public AccentMark AccentMark => TabStyle.GetAccentMark(Options.AccentColorHex is not null && !IsHighContrast);
    public TabStripStyle TabStyle => Options.TabStyle;
    public TabLook Look => Options.Look;

    private Color _hcWindow = Color.FromArgb(255, 0, 0, 0);
    private Color _hcWindowText = Color.FromArgb(255, 255, 255, 255);
    private Color _hcHighlight = Color.FromArgb(255, 0, 120, 215);
    private Color _hcHighlightText = Color.FromArgb(255, 255, 255, 255);
    private Color _hcGrayText = Color.FromArgb(255, 192, 192, 192);

    public StripTheme() => Refresh();

    public void Apply(StripVisualOptions options)
    {
        Options = options;
        Refresh();
    }

    public byte GetTintAlpha(BackdropTier tier)
    {
        return HasGlass ? TabStripStyles.GetBackgroundAlpha(TabStyle, tier, Options.TintOpacityPercent) : (byte)255;
    }

    public Color ParseAccentOrDefault(string? hexOverride)
    {
        if (IsHighContrast) { return _hcHighlight; }
        if (TabColorValidator.TryParseRgb(hexOverride, out byte r1, out byte g1, out byte b1))
        {
            return Color.FromArgb(255, r1, g1, b1);
        }

        return AccentBorder;
    }

    public static D2D1_COLOR_F? TryToD2DColor(string? hex) =>
        TabColorValidator.TryParseRgb(hex, out byte r, out byte g, out byte b)
            ? new D2D1_COLOR_F { r = r / 255f, g = g / 255f, b = b / 255f, a = 1f }
            : null;

    public void Refresh()
    {
        using RegistryKey? personalize = Registry.CurrentUser.OpenSubKey(
            @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        // Windows defaults to light mode when AppsUseLightTheme has never been written.
        IsLight = Look.IsLight(personalize?.GetValue("AppsUseLightTheme") is not int light || light != 0);
        IsTransparencyEnabled = personalize?.GetValue("EnableTransparency") is not int trans || trans != 0;

        HIGHCONTRASTW hc = new() { cbSize = (uint)sizeof(HIGHCONTRASTW) };
        IsHighContrast = PInvoke.SystemParametersInfo(
            SYSTEM_PARAMETERS_INFO_ACTION.SPI_GETHIGHCONTRAST, hc.cbSize, &hc, 0)
            && (hc.dwFlags & HIGHCONTRASTW_FLAGS.HCF_HIGHCONTRASTON) != 0;

        int anim = 1;
        bool ok = PInvoke.SystemParametersInfo(
            SYSTEM_PARAMETERS_INFO_ACTION.SPI_GETCLIENTAREAANIMATION, 0, &anim, 0);
        AreAnimationsEnabled = !ok || anim != 0;

        if (IsHighContrast)
        {
            _hcWindow = ReadSysColor(SYS_COLOR_INDEX.COLOR_WINDOW);
            _hcWindowText = ReadSysColor(SYS_COLOR_INDEX.COLOR_WINDOWTEXT);
            _hcHighlight = ReadSysColor(SYS_COLOR_INDEX.COLOR_HIGHLIGHT);
            _hcHighlightText = ReadSysColor(SYS_COLOR_INDEX.COLOR_HIGHLIGHTTEXT);
            _hcGrayText = ReadSysColor(SYS_COLOR_INDEX.COLOR_GRAYTEXT);
        }

        Palette = StripPalette.Create(Look, Options.AccentColorHex, IsLight, ReadWindowsAccent());
        RgbColor titleBar = TitleBarColor ?? StripPalette.GetDefaultTitleBar(IsLight);
        StripColors = Palette.ForStyle(TabStyle, Look, titleBar);
        // Popups do not use the accent-colored tab of the Filled style as their background.
        Panel = MatchesStrip && (Look.FollowsTitleBar || TabStyle == TabStripStyle.Blended) ? Palette.ForStyle(TabStripStyle.Blended, Look, titleBar) : Palette;
    }

    public bool HasGlass => TabStyle.HasOwnBackground() && !IsHighContrast && IsTransparencyEnabled;

    public Color TintColor(byte alpha) =>
        TabStyle == TabStripStyle.Floating ? Color.FromArgb(0, 0, 0, 0)
        : IsHighContrast ? _hcWindow
        : ToColor(StripColors.Strip, alpha);

    /// <summary>Background of an inactive tab in the Floating style, where no strip lies behind it.</summary>
    public D2D1_COLOR_F FloatingTabColorF => ToD2D(IsHighContrast ? _hcWindow : ToColor(StripColors.Strip));

    public Color ActivePillFill => IsHighContrast ? _hcHighlight : ToColor(StripColors.ActiveTab);

    // The other styles have no outline. On a connected tab it would even separate the tab from the window below.
    public Color ActivePillStroke =>
        IsHighContrast ? _hcHighlightText
        : TabStyle == TabStripStyle.Outlined ? AccentBorder
        : TabStyle is TabStripStyle.Pill or TabStripStyle.Compact or TabStripStyle.Floating ? ToColor(StripColors.Border)
        : Color.FromArgb(0, 0, 0, 0);

    public Color HoverPillFill => IsHighContrast ? _hcHighlight : ToColor(StripColors.ActiveTab, 140);

    public Color AccentBorder => IsHighContrast ? _hcHighlight : ToColor(StripColors.Accent);

    /// <summary>Text on a surface that is filled with <see cref="AccentBorder"/>.</summary>
    public Color AccentText => IsHighContrast ? _hcHighlightText : ToColor(StripColors.Accent.GetReadableText());

    public Color PanelColor => IsHighContrast ? _hcWindow : ToColor(Panel.ActiveTab);
    public Color PanelText => IsHighContrast ? _hcWindowText : ToColor(Panel.ActiveText);
    public Color PanelHintText => IsHighContrast ? _hcWindowText : ToColor(Panel.InactiveText.WithContrastOn(Panel.ActiveTab, 4.5));
    public Color PanelDisabledText => IsHighContrast ? _hcGrayText : ToColor(Panel.InactiveText.Mix(Panel.ActiveTab, 0.45));
    public Color PanelDivider => IsHighContrast ? _hcWindowText : ToColor(Panel.Border);
    public Color SelectionFill => IsHighContrast ? _hcHighlight : ToColor(Panel.Selection);
    public Color SelectionText => IsHighContrast ? _hcHighlightText : ToColor(Panel.ActiveText);

    public D2D1_COLOR_F DividerColorF => IsHighContrast ? ToD2D(_hcGrayText) : ToD2D(ToColor(StripColors.InactiveText, 90));

    /// <summary>
    /// Windows 11 draws this same half-transparent grey line around every window (measured on screen).
    /// The strip uses it too, so its sides continue the sides of the window on any desktop color.
    /// </summary>
    private static readonly Color s_windowLine = Color.FromArgb(102, 0x75, 0x75, 0x75);

    public Color OutlineColor =>
        IsHighContrast ? _hcWindowText
        : TabStyle == TabStripStyle.Floating ? ToColor(StripColors.Border)
        : s_windowLine;

    public D2D1_COLOR_F OutlineColorF => ToD2D(OutlineColor);

    public Color UnderlinedActiveFill => IsHighContrast ? _hcHighlight : ToColor(StripColors.ActiveTab, 150);

    public D2D1_COLOR_F AccentColorF => ToD2D(AccentBorder);

    public D2D1_COLOR_F ActiveText => IsHighContrast ? ToD2D(_hcHighlightText) : ToD2D(ToColor(StripColors.ActiveText));

    public D2D1_COLOR_F MutedText => IsHighContrast ? ToD2D(_hcWindowText) : ToD2D(ToColor(StripColors.InactiveText));

    public D2D1_COLOR_F SubtleText =>
        IsHighContrast ? ToD2D(_hcGrayText) : MutedText;

    public D2D1_COLOR_F NoticeBg =>
        IsHighContrast ? ToD2D(_hcWindow)
        : IsLight ? new() { r = 0.16f, g = 0.16f, b = 0.20f, a = 0.92f }
        : new() { r = 0.12f, g = 0.12f, b = 0.14f, a = 0.95f };

    public D2D1_COLOR_F NoticeText =>
        IsHighContrast ? ToD2D(_hcWindowText) : new() { r = 1f, g = 1f, b = 1f, a = 1f };

    public D2D1_COLOR_F CloseHoverFill =>
        ToD2D(IsHighContrast ? _hcHighlight : ToColor(StripColors.ActiveText, 25));

    public static D2D1_COLOR_F WarningDot => new() { r = 0.95f, g = 0.62f, b = 0.08f, a = 1f };

    public uint BorderColorRef => ToColorRef(IsHighContrast ? _hcWindowText : ToColor(StripColors.Border));

    /// <summary>Converts to COLORREF, the 0x00BBGGRR format that classic Win32 drawing uses.</summary>
    public static uint ToColorRef(Color c) => (uint)((c.B << 16) | (c.G << 8) | c.R);

    private static RgbColor? ReadWindowsAccent()
    {
        using RegistryKey? dwm = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
        // Windows stores this value as 0xAABBGGRR.
        return dwm?.GetValue("AccentColor") is int abgr
            ? new RgbColor((byte)abgr, (byte)(abgr >> 8), (byte)(abgr >> 16))
            : null;
    }

    private static Color ToColor(RgbColor c, byte alpha = 255) => Color.FromArgb(alpha, c.R, c.G, c.B);

    private static Color ReadSysColor(SYS_COLOR_INDEX index)
    {
        uint colorRef = PInvoke.GetSysColor(index);
        return Color.FromArgb(255, (byte)(colorRef & 0xFF), (byte)((colorRef >> 8) & 0xFF), (byte)((colorRef >> 16) & 0xFF));
    }

    public static D2D1_COLOR_F ToD2D(Color c) =>
        new() { r = c.R / 255f, g = c.G / 255f, b = c.B / 255f, a = c.A / 255f };
}
