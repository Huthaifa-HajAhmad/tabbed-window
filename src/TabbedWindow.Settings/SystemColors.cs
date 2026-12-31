using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using TabbedWindow.Core;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace TabbedWindow.Settings;

/// <summary>Reads the Windows colors that themes depend on and converts theme colors for WinUI.</summary>
internal static class SystemColors
{
    public static bool IsHighContrast => new AccessibilitySettings().HighContrast;

    public static StripPalette CreatePalette(TabLook look, string? accentHex)
    {
        Color accent = new UISettings().GetColorValue(UIColorType.Accent);
        return StripPalette.Create(look, accentHex, IsLight(look), new RgbColor(accent.R, accent.G, accent.B));
    }

    /// <summary>Title bar color of the example window. The real strip reads the color from the app below it.</summary>
    public static RgbColor GetExampleTitleBar(TabLook look, StripPalette palette) =>
        look.FollowsTitleBar ? StripPalette.GetDefaultTitleBar(IsLight(look)) : palette.ActiveTab;

    private static bool IsLight(TabLook look)
    {
        // Windows uses a white background in light mode and a black one in dark mode.
        // Application.RequestedTheme is not used, because it keeps the value from the start of the program.
        return look.IsLight(new UISettings().GetColorValue(UIColorType.Background).R > 127);
    }

    public static SolidColorBrush ToBrush(this RgbColor color, byte alpha = 255) =>
        new(Color.FromArgb(alpha, color.R, color.G, color.B));

    public static Brush HighContrastBrush(string name) => (Brush)Application.Current.Resources[$"SystemColor{name}ColorBrush"];
}
