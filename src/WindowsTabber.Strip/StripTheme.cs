using Microsoft.Win32;
using Windows.UI;
using Windows.Win32;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;
using WindowsTabber.Core;

namespace WindowsTabber.Strip;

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
    public TabStripStyle TabStyle { get; private set; } = TabStripStyle.Pill;
    public int TintOpacityPercent { get; private set; } = 75;
    public string? CustomAccentHex { get; private set; }

    private Color _hcWindow = Color.FromArgb(255, 0, 0, 0);
    private Color _hcWindowText = Color.FromArgb(255, 255, 255, 255);
    private Color _hcHighlight = Color.FromArgb(255, 0, 120, 215);
    private Color _hcHighlightText = Color.FromArgb(255, 255, 255, 255);
    private Color _hcGrayText = Color.FromArgb(255, 192, 192, 192);

    public StripTheme() => Refresh();

    public void SetVisualCustomization(TabStripStyle style, int tintOpacityPercent, string? accentColorHex)
    {
        TabStyle = style;
        TintOpacityPercent = Math.Clamp(tintOpacityPercent, 0, 100);
        CustomAccentHex = TabColorValidator.TryNormalizeHex(accentColorHex, out string? norm) ? norm : null;
    }

    public byte GetTintAlpha(BackdropTier tier)
    {
        if (tier == BackdropTier.SolidThemed || IsHighContrast || !IsTransparencyEnabled) { return 255; }
        double t = TintOpacityPercent / 100.0;
        int min = tier == BackdropTier.BlurredWallpaper ? 95 : 70;
        int max = tier == BackdropTier.BlurredWallpaper ? 245 : 240;
        return (byte)Math.Clamp((int)Math.Round(min + ((max - min) * t)), 0, 255);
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
        IsLight = personalize?.GetValue("AppsUseLightTheme") is not int light || light != 0;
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
    }

    public Color TintColor(byte alpha) =>
        IsHighContrast
            ? _hcWindow
            : (IsLight ? Color.FromArgb(alpha, 243, 243, 243) : Color.FromArgb(alpha, 32, 32, 32));

    public Color ActivePillFill =>
        IsHighContrast
            ? _hcHighlight
            : (IsLight ? Color.FromArgb(230, 255, 255, 255) : Color.FromArgb(225, 58, 58, 64));

    public Color ActivePillStroke =>
        IsHighContrast
            ? _hcHighlightText
            : (IsLight ? Color.FromArgb(24, 0, 0, 0) : Color.FromArgb(24, 255, 255, 255));

    public Color HoverPillFill =>
        IsHighContrast
            ? _hcHighlight
            : (IsLight ? Color.FromArgb(16, 0, 0, 0) : Color.FromArgb(18, 255, 255, 255));

    public Color AccentBorder =>
        IsHighContrast
            ? _hcHighlight
            : TabColorValidator.TryParseRgb(CustomAccentHex, out byte r, out byte g, out byte b)
                ? Color.FromArgb(255, r, g, b)
                : Color.FromArgb(255, 124, 58, 237);

    public D2D1_COLOR_F DividerColorF =>
        IsHighContrast ? ToD2D(_hcGrayText)
        : IsLight ? new() { r = 0f, g = 0f, b = 0f, a = 0.16f }
        : new() { r = 1f, g = 1f, b = 1f, a = 0.18f };

    public Color UnderlinedActiveFill =>
        IsHighContrast ? _hcHighlight
        : IsLight ? Color.FromArgb(110, 255, 255, 255)
        : Color.FromArgb(90, 255, 255, 255);

    public D2D1_COLOR_F AccentColorF => ToD2D(AccentBorder);

    public D2D1_COLOR_F ActiveText =>
        IsHighContrast ? ToD2D(_hcHighlightText)
        : IsLight ? new() { r = 0.08f, g = 0.08f, b = 0.1f, a = 1f }
        : new() { r = 0.97f, g = 0.97f, b = 0.99f, a = 1f };

    // Darker light-theme grey (~0.27) and brighter dark-theme grey (~0.85) keep >= 4.5:1 contrast over glass.
    public D2D1_COLOR_F MutedText =>
        IsHighContrast ? ToD2D(_hcWindowText)
        : IsLight ? new() { r = 0.27f, g = 0.27f, b = 0.30f, a = 1f }
        : new() { r = 0.85f, g = 0.85f, b = 0.88f, a = 1f };

    public D2D1_COLOR_F SubtleText =>
        IsHighContrast ? ToD2D(_hcGrayText) : MutedText;

    public D2D1_COLOR_F NoticeBg =>
        IsHighContrast ? ToD2D(_hcWindow)
        : IsLight ? new() { r = 0.16f, g = 0.16f, b = 0.20f, a = 0.92f }
        : new() { r = 0.12f, g = 0.12f, b = 0.14f, a = 0.95f };

    public D2D1_COLOR_F NoticeText =>
        IsHighContrast ? ToD2D(_hcWindowText) : new() { r = 1f, g = 1f, b = 1f, a = 1f };

    public D2D1_COLOR_F CloseHoverFill =>
        IsHighContrast ? ToD2D(_hcHighlight)
        : IsLight ? new() { r = 0f, g = 0f, b = 0f, a = 0.08f }
        : new() { r = 1f, g = 1f, b = 1f, a = 0.11f };

    public static D2D1_COLOR_F WarningDot => new() { r = 0.95f, g = 0.62f, b = 0.08f, a = 1f };

    public uint BorderColorRef => IsHighContrast
        ? (uint)((_hcWindowText.B << 16) | (_hcWindowText.G << 8) | _hcWindowText.R)
        : (IsLight ? 0x00D0D0D0u : 0x004A4A4Au);

    private static Color ReadSysColor(SYS_COLOR_INDEX index)
    {
        uint colorRef = PInvoke.GetSysColor(index);
        return Color.FromArgb(255, (byte)(colorRef & 0xFF), (byte)((colorRef >> 8) & 0xFF), (byte)((colorRef >> 16) & 0xFF));
    }

    private static D2D1_COLOR_F ToD2D(Color c) =>
        new() { r = c.R / 255f, g = c.G / 255f, b = c.B / 255f, a = c.A / 255f };
}
