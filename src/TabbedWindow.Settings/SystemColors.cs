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
        UISettings windows = new();
        Color accent = windows.GetColorValue(UIColorType.Accent);
        // Windows uses a white background in light mode and a black one in dark mode.
        // Application.RequestedTheme is not used, because it keeps the value from the start of the program.
        bool windowsIsLight = windows.GetColorValue(UIColorType.Background).R > 127;
        return StripPalette.Create(look, accentHex, look.IsLight(windowsIsLight), new RgbColor(accent.R, accent.G, accent.B));
    }

    public static SolidColorBrush ToBrush(this RgbColor color, byte alpha = 255) =>
        new(Color.FromArgb(alpha, color.R, color.G, color.B));

    public static Brush HighContrastBrush(string name) => (Brush)Application.Current.Resources[$"SystemColor{name}ColorBrush"];
}
