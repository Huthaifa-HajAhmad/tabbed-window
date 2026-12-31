using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using TabbedWindow.Core;

namespace TabbedWindow.Settings;

/// <summary>Shows every color theme as a small tab strip. A click chooses the theme.</summary>
public sealed partial class ThemeGallery : UserControl
{
    private static readonly (ColorTheme Theme, string Name)[] s_themes =
    [
        (ColorTheme.Classic, "Same as app"), (ColorTheme.WindowsAccent, "Windows color"), (ColorTheme.Graphite, "Graphite"),
        (ColorTheme.Ocean, "Ocean"), (ColorTheme.Forest, "Forest"), (ColorTheme.Sunset, "Sunset"),
        (ColorTheme.Rose, "Rose"), (ColorTheme.Lavender, "Lavender"), (ColorTheme.Custom, "Your color")
    ];

    private readonly StripPalette?[] _shown = new StripPalette?[s_themes.Length];
    private bool _isUpdating;

    public event Action<ColorTheme>? ThemePicked;

    public ThemeGallery()
    {
        InitializeComponent();
        foreach ((ColorTheme theme, string name) in s_themes)
        {
            GridViewItem tile = new() { Tag = theme, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(6) };
            AutomationProperties.SetName(tile, name);
            Tiles.Items.Add(tile);
        }
    }

    public void Show(AppSettings settings)
    {
        TabLook look = settings.Look ?? new TabLook();
        _isUpdating = true;
        for (int i = 0; i < s_themes.Length; i++)
        {
            // Most edits, such as a new corner size, do not change these colors.
            TabLook tile = look with { Theme = s_themes[i].Theme };
            StripPalette theme = SystemColors.CreatePalette(tile, settings.AccentColorHex);
            StripPalette palette = theme.ForStyle(TabStripStyle.Connected, tile, SystemColors.GetExampleTitleBar(tile, theme));
            if (palette != _shown[i]) { ((GridViewItem)Tiles.Items[i]).Content = CreateTile(palette, s_themes[i].Name); }
            _shown[i] = palette;
            if (s_themes[i].Theme == look.Theme) { Tiles.SelectedIndex = i; }
        }

        _isUpdating = false;
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isUpdating && Tiles.SelectedItem is GridViewItem { Tag: ColorTheme theme }) { ThemePicked?.Invoke(theme); }
    }

    private static StackPanel CreateTile(StripPalette palette, string name)
    {
        Border tab = new()
        {
            Width = 48,
            Height = 20,
            CornerRadius = new CornerRadius(5, 5, 0, 0),
            Background = palette.ActiveTab.ToBrush(),
            Child = CreateBar(26, palette.Accent.ToBrush())
        };
        Border strip = new()
        {
            Height = 26,
            Padding = new Thickness(5, 6, 5, 0),
            Background = palette.Strip.ToBrush(),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { tab, CreateBar(26, palette.InactiveText.ToBrush(150)) } }
        };
        Border window = new()
        {
            Width = 116,
            Height = 54,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            BorderBrush = palette.Border.ToBrush(),
            Background = palette.ActiveTab.ToBrush(),
            Child = new StackPanel { Children = { strip } }
        };
        return new StackPanel
        {
            Spacing = 6,
            Children = { window, new TextBlock { Text = name, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center } }
        };
    }

    private static Border CreateBar(double width, Microsoft.UI.Xaml.Media.Brush brush) =>
        new() { Width = width, Height = 4, CornerRadius = new CornerRadius(2), Background = brush, VerticalAlignment = VerticalAlignment.Center };
}
