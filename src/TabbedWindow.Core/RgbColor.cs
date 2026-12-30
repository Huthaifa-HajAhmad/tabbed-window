namespace TabbedWindow.Core;

/// <summary>
/// Opaque color with the small amount of math that themes need.
/// </summary>
public readonly record struct RgbColor(byte R, byte G, byte B)
{
    public static RgbColor White => new(255, 255, 255);
    public static RgbColor Black => new(0, 0, 0);

    public static RgbColor? TryParse(string? hex) =>
        TabColorValidator.TryParseRgb(hex, out byte r, out byte g, out byte b) ? new RgbColor(r, g, b) : null;

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>Mixes in another color. An amount of 0 changes nothing and 1 replaces this color.</summary>
    public RgbColor Mix(RgbColor other, double amount) => new(
        MixChannel(R, other.R, amount), MixChannel(G, other.G, amount), MixChannel(B, other.B, amount));

    /// <summary>
    /// WCAG contrast ratio, from 1 (identical) to 21 (black on white).
    /// WCAG is the web accessibility standard that defines how readable text must be.
    /// </summary>
    public static double Contrast(RgbColor a, RgbColor b)
    {
        double la = a.Luminance, lb = b.Luminance;
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>Moves this color toward black or white until it is visible on the background.</summary>
    public RgbColor WithContrastOn(RgbColor background, double minimum)
    {
        RgbColor target = background.GetReadableText();
        RgbColor result = this;
        for (double amount = 0.1; amount <= 1.0 && Contrast(result, background) < minimum; amount += 0.1)
        {
            result = Mix(target, amount);
        }

        return result;
    }

    /// <summary>Black or white, whichever is easier to read on this color.</summary>
    public RgbColor GetReadableText() => Contrast(White, this) >= Contrast(Black, this) ? White : Black;

    private double Luminance => (0.2126 * Linear(R)) + (0.7152 * Linear(G)) + (0.0722 * Linear(B));

    private static double Linear(byte channel)
    {
        double c = channel / 255.0;
        return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static byte MixChannel(byte from, byte to, double amount) =>
        (byte)Math.Round(from + ((to - from) * amount));
}
