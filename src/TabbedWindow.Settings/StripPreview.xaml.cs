using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TabbedWindow.Core;

namespace TabbedWindow.Settings;

/// <summary>
/// Draws a small window with a tab strip. It uses the same colors and sizes as the real strip.
/// </summary>
public sealed partial class StripPreview : UserControl
{
    private const string CloseGlyph = "\uE8BB", AddGlyph = "\uE710";
    private static readonly (string Title, string Glyph)[] s_tabs =
        [("Quarterly report", "\uE8A5"), ("Meeting notes", "\uE70B"), ("Inbox", "\uE715")];

    private sealed record Colors(Brush Strip, Brush Border, Brush ActiveTab, Brush ActiveText, Brush InactiveText, Brush Accent, Brush Window, Brush? InactiveTab = null);

    public StripPreview() => InitializeComponent();

    public void Show(AppSettings settings)
    {
        TabLook look = settings.Look ?? new TabLook();
        Colors colors = GetColors(settings, look);
        double radius = look.CornerRadiusDips == 0 ? 0 : look.CornerRadiusDips + 2;
        bool hasGap = settings.StripGapDips > 0;

        StripBorder.Height = StripGeometry.GetStripHeightDips(settings.TabStyle);
        bool isFloating = settings.TabStyle == TabStripStyle.Floating;
        StripBorder.Background = isFloating ? null : colors.Strip;
        StripBorder.BorderBrush = isFloating ? null : colors.Border;
        StripBorder.BorderThickness = new Thickness(1, 1, 1, hasGap ? 1 : 0);
        StripBorder.CornerRadius = new CornerRadius(radius, radius, hasGap ? radius : 0, hasGap ? radius : 0);

        WindowBody.Margin = new Thickness(0, settings.StripGapDips, 0, 0);
        WindowBody.CornerRadius = hasGap ? new CornerRadius(8, 8, 0, 0) : default;
        WindowBody.Background = colors.Window;
        foreach (Microsoft.UI.Xaml.Shapes.Rectangle line in new[] { TextLine1, TextLine2, TextLine3 })
        {
            line.Fill = colors.InactiveText;
            line.Opacity = 0.25;
        }

        AccentMark mark = settings.TabStyle.GetAccentMark(settings.AccentColorHex is not null && !SystemColors.IsHighContrast);
        ShowTabs(settings.TabStyle, mark, look, isFloating ? colors with { InactiveTab = colors.Strip } : colors);
    }

    private void ShowTabs(TabStripStyle style, AccentMark mark, TabLook look, Colors colors)
    {
        double pad = StripOverflowLayout.OuterPaddingDip;
        TabsGrid.Padding = new Thickness(pad, pad, pad, style == TabStripStyle.Connected ? 0 : pad);
        TabsGrid.Children.Clear();
        TabsGrid.ColumnDefinitions.Clear();
        for (int i = 0; i < s_tabs.Length; i++)
        {
            TabsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = look.MaxTabWidthDips });
            Border tab = CreateTab(i, style, mark, look, colors);
            Grid.SetColumn(tab, i);
            TabsGrid.Children.Add(tab);
        }

        if (!look.ShowAddButton) { return; }
        TabsGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(StripOverflowLayout.AddButtonWidthDip) });
        FontIcon add = new() { Glyph = AddGlyph, FontSize = 11, Foreground = colors.InactiveText };
        Grid.SetColumn(add, s_tabs.Length);
        TabsGrid.Children.Add(add);
    }

    private static Border CreateTab(int index, TabStripStyle style, AccentMark mark, TabLook look, Colors colors)
    {
        bool isActive = index == 0;
        double radius = look.CornerRadiusDips, bottom = style == TabStripStyle.Connected ? 0 : radius;
        Grid content = CreateTabContent(index, look, isActive ? colors.ActiveText : colors.InactiveText);
        if (isActive && mark != AccentMark.None)
        {
            Border line = new() { Height = 2.5, CornerRadius = new CornerRadius(1.25), Background = colors.Accent, VerticalAlignment = mark == AccentMark.TopLine ? VerticalAlignment.Top : VerticalAlignment.Bottom };
            if (mark == AccentMark.ShortBottomLine) { line.Width = 20; }
            Grid.SetColumnSpan(line, 3);
            content.Children.Add(line);
        }

        return new Border
        {
            Child = content,
            Padding = new Thickness(10, 0, 8, 0),
            CornerRadius = new CornerRadius(radius, radius, bottom, bottom),
            Background = isActive ? colors.ActiveTab : colors.InactiveTab,
            BorderBrush = isActive && style == TabStripStyle.Outlined ? colors.Accent : colors.Border,
            BorderThickness = new Thickness(HasOutline(style, isActive) ? 1 : 0)
        };
    }

    private static bool HasOutline(TabStripStyle style, bool isActive) =>
        style == TabStripStyle.Floating || (isActive && style is TabStripStyle.Pill or TabStripStyle.Compact or TabStripStyle.Outlined);

    private static Grid CreateTabContent(int index, TabLook look, Brush foreground)
    {
        bool isActive = index == 0;
        Grid content = new() { ColumnSpacing = 8 };
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // In "only under the mouse" mode the preview shows no close button, because no tab is under the mouse.
        bool showClose = look.CloseButton == CloseButtonVisibility.Always || (isActive && look.CloseButton == CloseButtonVisibility.ActiveAndHovered);
        if (look.ShowIcons) { Add(content, 0, new FontIcon { Glyph = s_tabs[index].Glyph, FontSize = 14, Foreground = foreground }); }
        if (showClose) { Add(content, 2, new FontIcon { Glyph = CloseGlyph, FontSize = 9, Foreground = foreground }); }
        Add(content, 1, new TextBlock
        {
            Text = s_tabs[index].Title,
            FontSize = look.TextSizeDips,
            FontWeight = isActive ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = foreground,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center
        });
        return content;
    }

    private static void Add(Grid grid, int column, FrameworkElement element)
    {
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    private static Colors GetColors(AppSettings settings, TabLook look)
    {
        if (SystemColors.IsHighContrast)
        {
            Brush window = SystemColors.HighContrastBrush("Window"), text = SystemColors.HighContrastBrush("WindowText");
            Brush highlight = SystemColors.HighContrastBrush("Highlight");
            return new Colors(window, text, highlight, SystemColors.HighContrastBrush("HighlightText"), text, highlight, window);
        }

        StripPalette theme = SystemColors.CreatePalette(look, settings.AccentColorHex);
        RgbColor titleBar = SystemColors.GetExampleTitleBar(look, theme);
        StripPalette palette = theme.ForStyle(settings.TabStyle, look, titleBar);
        return new Colors(
            palette.Strip.ToBrush(GetStripAlpha(settings)), palette.Border.ToBrush(), palette.ActiveTab.ToBrush(),
            palette.ActiveText.ToBrush(), palette.InactiveText.ToBrush(), palette.Accent.ToBrush(), titleBar.ToBrush());
    }

    private static byte GetStripAlpha(AppSettings settings) =>
        TabStripStyles.GetBackgroundAlpha(settings.TabStyle, settings.BackdropTier, settings.TintOpacityPercent);
}
