using Microsoft.Win32;
using Windows.UI;
using Windows.Win32;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace WindowsTabber.Strip;

/// <summary>
/// Cached Windows 11 appearance settings and high-contrast-safe colors for the tab strip.
/// Refresh on WM_SETTINGCHANGE instead of reading the registry on every paint.
/// </summary>
internal sealed unsafe class StripTheme
{
    public bool IsLight { get; private set; } = true;
    public bool IsHighContrast { get; private set; }
    public bool IsTransparencyEnabled { get; private set; } = true;
    public bool AreAnimationsEnabled { get; private set; } = true;

    public StripTheme() => Refresh();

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
    }

    public Color TintColor(byte alpha) =>
        IsHighContrast
            ? (IsLight ? Color.FromArgb(255, 255, 255, 255) : Color.FromArgb(255, 0, 0, 0))
            : (IsLight ? Color.FromArgb(alpha, 243, 243, 243) : Color.FromArgb(alpha, 32, 32, 32));

    public Color ActivePillFill =>
        IsHighContrast
            ? Color.FromArgb(255, 0, 120, 215)
            : (IsLight ? Color.FromArgb(230, 255, 255, 255) : Color.FromArgb(225, 58, 58, 64));

    public Color ActivePillStroke =>
        IsHighContrast
            ? Color.FromArgb(255, 255, 255, 255)
            : (IsLight ? Color.FromArgb(24, 0, 0, 0) : Color.FromArgb(24, 255, 255, 255));

    public Color HoverPillFill =>
        IsLight ? Color.FromArgb(16, 0, 0, 0) : Color.FromArgb(18, 255, 255, 255);

    public D2D1_COLOR_F ActiveText =>
        IsHighContrast && !IsLight ? new() { r = 1f, g = 1f, b = 1f, a = 1f }
        : IsLight ? new() { r = 0.08f, g = 0.08f, b = 0.1f, a = 1f }
        : new() { r = 0.97f, g = 0.97f, b = 0.99f, a = 1f };

    // Darker light-theme grey (~0.27) and brighter dark-theme grey (~0.85) keep >= 4.5:1 contrast over glass.
    public D2D1_COLOR_F MutedText =>
        IsLight ? new() { r = 0.27f, g = 0.27f, b = 0.30f, a = 1f }
        : new() { r = 0.85f, g = 0.85f, b = 0.88f, a = 1f };

    public D2D1_COLOR_F CloseHoverFill =>
        IsLight ? new() { r = 0f, g = 0f, b = 0f, a = 0.08f }
        : new() { r = 1f, g = 1f, b = 1f, a = 0.11f };

    public static D2D1_COLOR_F WarningDot => new() { r = 0.95f, g = 0.62f, b = 0.08f, a = 1f };

    public uint BorderColorRef => IsLight ? 0x00D0D0D0u : 0x004A4A4Au;
}
