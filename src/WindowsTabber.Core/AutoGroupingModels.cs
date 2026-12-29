namespace WindowsTabber.Core;

/// <summary>
/// Visual layout style for the tab strip. Compact reduces the strip height from 36 DIP to 30 DIP.
/// </summary>
public enum TabStripStyle
{
    Pill = 0,
    Underlined = 1,
    Compact = 2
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
    public const string DefaultAccentHex = "#7C3AED";

    public static IReadOnlyList<TabColorPreset> Presets { get; } =
    [
        new("Violet", "#7C3AED"),
        new("Blue", "#2563EB"),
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
