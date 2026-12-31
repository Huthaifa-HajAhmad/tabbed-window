using System.Text.Json.Serialization;

namespace TabbedWindow.Core;

/// <summary>
/// Named color sets for the tab strip and its popups. Each one has a light and a dark version.
/// </summary>
public enum ColorTheme
{
    Classic = 0,
    WindowsAccent = 1,
    Graphite = 2,
    Ocean = 3,
    Forest = 4,
    Sunset = 5,
    Rose = 6,
    Lavender = 7,
    Custom = 8
}

public enum ColorMode
{
    System = 0,
    Light = 1,
    Dark = 2
}

public enum CloseButtonVisibility
{
    ActiveAndHovered = 0,
    HoveredOnly = 1,
    Always = 2
}

/// <summary>
/// Everything the user can change about how tabs look, apart from the tab style and backdrop.
/// A DIP (device-independent pixel) is one pixel at 100% Windows scaling.
/// </summary>
public sealed record TabLook(
    ColorTheme Theme = ColorTheme.Classic,
    ColorMode Mode = ColorMode.System,
    int CornerRadiusDips = 7,
    int MaxTabWidthDips = 228,
    int TextSizeDips = 12,
    bool ShowIcons = true,
    CloseButtonVisibility CloseButton = CloseButtonVisibility.ActiveAndHovered,
    bool ShowAddButton = true)
{
    public const int MaxCornerRadiusDips = 12;
    public const int MinTabWidthDips = 140;
    public const int LargestTabWidthDips = 360;
    public const int MinTextSizeDips = 11;
    public const int MaxTextSizeDips = 15;

    /// <summary>
    /// Classic takes the color of the app's title bar. Settings calls it "Same as app". Every other theme is a
    /// color that the user chose, so it wins over the title bar.
    /// </summary>
    [JsonIgnore]
    public bool FollowsTitleBar => Theme == ColorTheme.Classic;

    public bool IsLight(bool windowsIsLight) => Mode switch
    {
        ColorMode.Light => true,
        ColorMode.Dark => false,
        _ => windowsIsLight
    };
}

public static class TabLookValidator
{
    public static TabLook Validate(TabLook? raw, List<string> warnings)
    {
        if (raw is null) { return new TabLook(); }
        return raw with
        {
            Theme = KnownOrDefault(raw.Theme, "theme", warnings),
            Mode = KnownOrDefault(raw.Mode, "mode", warnings),
            CloseButton = KnownOrDefault(raw.CloseButton, "closeButton", warnings),
            CornerRadiusDips = Clamp(raw.CornerRadiusDips, 0, TabLook.MaxCornerRadiusDips, "cornerRadiusDips", warnings),
            MaxTabWidthDips = Clamp(raw.MaxTabWidthDips, TabLook.MinTabWidthDips, TabLook.LargestTabWidthDips, "maxTabWidthDips", warnings),
            TextSizeDips = Clamp(raw.TextSizeDips, TabLook.MinTextSizeDips, TabLook.MaxTextSizeDips, "textSizeDips", warnings)
        };
    }

    private static T KnownOrDefault<T>(T value, string name, List<string> warnings) where T : struct, Enum
    {
        if (Enum.IsDefined(value)) { return value; }
        warnings.Add($"Unknown look.{name} '{value}'; the default is used.");
        return default;
    }

    private static int Clamp(int value, int min, int max, string name, List<string> warnings)
    {
        int clamped = Math.Clamp(value, min, max);
        if (clamped != value) { warnings.Add($"look.{name} {value} changed to {clamped} (allowed: {min} to {max})."); }
        return clamped;
    }
}
