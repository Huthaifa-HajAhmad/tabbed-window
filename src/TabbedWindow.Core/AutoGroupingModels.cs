namespace TabbedWindow.Core;

/// <summary>
/// Visual layout style for the tab strip. Connected joins the active tab to the window below it.
/// Compact reduces the strip height from 36 DIP to 30 DIP. Blended uses the color of the window's own title bar.
/// Floating shows separate tabs without a bar behind them. Filled paints the active tab in the accent color.
/// Outlined draws an accent-colored line around the active tab.
/// </summary>
public enum TabStripStyle
{
    Pill = 0,
    Underlined = 1,
    Compact = 2,
    Connected = 3,
    Blended = 4,
    Floating = 5,
    Filled = 6,
    Outlined = 7
}

public static class TabStripStyles
{
    private const int LowestAlpha = 26; // About 10%. The strip keeps a little of its color, so the user can still see where it is.

    /// <summary>Glass and blurred wallpaper are only possible behind a strip that paints its own background.</summary>
    public static bool HasOwnBackground(this TabStripStyle style) => style is not TabStripStyle.Floating;

    /// <summary>How much of the strip color covers the glass or the wallpaper: 0 is nothing, 255 is everything.</summary>
    public static byte GetBackgroundAlpha(TabStripStyle style, BackdropTier tier, int tintPercent) =>
        tier == BackdropTier.SolidThemed || !style.HasOwnBackground()
            ? (byte)255
            : (byte)Math.Round(LowestAlpha + ((255 - LowestAlpha) * tintPercent / 100.0));
}

/// <summary>
/// Transparent, opt-in rule describing when a window may be auto-grouped.
/// Either ProcessName, TitleContains, or both must be non-empty.
/// </summary>
public sealed record AutoGroupingRule(
    Guid Id,
    string Name,
    bool Enabled,
    string? ProcessName,
    string? TitleContains);

public sealed record TabColorPreset(string Name, string Hex);

/// <summary>
/// Validates and normalizes hex accent colors (#RRGGBB) used for global or per-tab highlights.
/// </summary>
public static class TabColorValidator
{
    public const string DefaultAccentHex = "#2563EB";

    public static IReadOnlyList<TabColorPreset> Presets { get; } =
    [
        new("Blue", "#2563EB"),
        new("Violet", "#7C3AED"),
        new("Teal", "#0D9488"),
        new("Green", "#16A34A"),
        new("Amber", "#D97706"),
        new("Rose", "#E11D48"),
        new("Slate", "#64748B")
    ];

    public static bool TryNormalizeHex(string? raw, out string? normalized)
    {
        normalized = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        string trimmed = raw.Trim();
        if (trimmed.StartsWith('#'))
        {
            trimmed = trimmed[1..];
        }

        if (trimmed.Length != 6)
        {
            return false;
        }

        for (int i = 0; i < 6; i++)
        {
            if (!Uri.IsHexDigit(trimmed[i]))
            {
                return false;
            }
        }

        normalized = "#" + trimmed.ToUpperInvariant();
        return true;
    }

    public static bool TryParseRgb(string? hex, out byte r, out byte g, out byte b)
    {
        r = 0;
        g = 0;
        b = 0;
        if (!TryNormalizeHex(hex, out string? norm) || norm is null)
        {
            return false;
        }

        r = Convert.ToByte(norm.Substring(1, 2), 16);
        g = Convert.ToByte(norm.Substring(3, 2), 16);
        b = Convert.ToByte(norm.Substring(5, 2), 16);
        return true;
    }
}
