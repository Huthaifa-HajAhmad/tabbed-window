using System.Globalization;

namespace TabbedWindow.FixtureApp;

internal sealed record FixtureOptions(
    string Title,
    string? Subtitle,
    int X,
    int Y,
    int Width,
    int Height,
    int MinWidth,
    int MinHeight,
    bool Translucent,
    byte Alpha,
    uint? BackgroundColorRef,
    uint? TitleBarColorRef,
    bool VetoClose,
    int HangMs,
    string? ReadyFilePath)
{
    public static FixtureOptions Parse(string[] args)
    {
        string title = "Fixture Window";
        string? subtitle = null;
        int x = 220, y = 200, width = 760, height = 500, minWidth = 200, minHeight = 140, hangMs = 0;
        bool translucent = false, vetoClose = false;
        byte alpha = 170;
        uint? bgColor = null, titleBarColor = null;
        string? readyFile = null;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg == "--title" && i + 1 < args.Length) { title = args[++i]; }
            else if (arg == "--subtitle" && i + 1 < args.Length) { subtitle = args[++i]; }
            else if (arg == "--x" && i + 1 < args.Length) { x = ParseInt(args[++i], x); }
            else if (arg == "--y" && i + 1 < args.Length) { y = ParseInt(args[++i], y); }
            else if (arg == "--width" && i + 1 < args.Length) { width = ParseInt(args[++i], width); }
            else if (arg == "--height" && i + 1 < args.Length) { height = ParseInt(args[++i], height); }
            else if (arg == "--min-width" && i + 1 < args.Length) { minWidth = ParseInt(args[++i], minWidth); }
            else if (arg == "--min-height" && i + 1 < args.Length) { minHeight = ParseInt(args[++i], minHeight); }
            else if (arg == "--translucent") { translucent = true; }
            else if (arg == "--alpha" && i + 1 < args.Length) { alpha = (byte)Math.Clamp(ParseInt(args[++i], alpha), 60, 255); }
            else if (arg == "--bg-hex" && i + 1 < args.Length) { bgColor = ParseRgbHexToColorRef(args[++i]); }
            else if (arg == "--title-bar-hex" && i + 1 < args.Length) { titleBarColor = ParseRgbHexToColorRef(args[++i]); }
            else if (arg == "--veto-close") { vetoClose = true; }
            else if (arg == "--hang-ms" && i + 1 < args.Length) { hangMs = ParseInt(args[++i], hangMs); }
            else if (arg == "--ready-file" && i + 1 < args.Length) { readyFile = args[++i]; }
        }

        return new FixtureOptions(title, subtitle, x, y, width, height, minWidth, minHeight, translucent, alpha, bgColor, titleBarColor, vetoClose, hangMs, readyFile);
    }

    private static int ParseInt(string value, int fallback) =>
        int.TryParse(value, CultureInfo.InvariantCulture, out int parsed) ? parsed : fallback;

    private static uint? ParseRgbHexToColorRef(string hex)
    {
        string clean = hex.TrimStart('#');
        if (clean.Length != 6 || !uint.TryParse(clean, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
        {
            return null;
        }

        // Win32 COLORREF uses 0x00BBGGRR byte order.
        uint r = (rgb >> 16) & 0xFF;
        uint g = (rgb >> 8) & 0xFF;
        uint b = rgb & 0xFF;
        return (b << 16) | (g << 8) | r;
    }
}
