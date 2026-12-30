using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TabbedWindow.Core;
using Windows.UI;

namespace TabbedWindow.Settings;

/// <summary>Ready-made accent colors, a free color picker and a way back to the theme's own color.</summary>
public sealed partial class AccentPicker : UserControl
{
    private RgbColor? _current;
    private bool _isUpdating;

    /// <summary>Gives the chosen color as #RRGGBB, or null for the theme's own color.</summary>
    public event Action<string?>? AccentPicked;

    public AccentPicker()
    {
        InitializeComponent();
        foreach (TabColorPreset preset in TabColorValidator.Presets)
        {
            RadioButton swatch = new()
            {
                Tag = preset.Hex,
                GroupName = "Accent",
                Style = (Style)Application.Current.Resources["SwatchStyle"],
                Background = RgbColor.TryParse(preset.Hex)!.Value.ToBrush()
            };
            AutomationProperties.SetName(swatch, preset.Name);
            ToolTipService.SetToolTip(swatch, preset.Name);
            swatch.Checked += OnSwatchChecked;
            Swatches.Children.Add(swatch);
        }
    }

    public void Show(string? accentHex)
    {
        _current = RgbColor.TryParse(accentHex);
        _isUpdating = true;
        foreach (RadioButton swatch in Swatches.Children.Cast<RadioButton>()) { swatch.IsChecked = (string)swatch.Tag == _current?.ToHex(); }
        ResetButton.IsEnabled = _current is not null;
        _isUpdating = false;
    }

    private void OnSwatchChecked(object sender, RoutedEventArgs e)
    {
        if (!_isUpdating) { AccentPicked?.Invoke((string)((RadioButton)sender).Tag); }
    }

    private void OnFlyoutOpening(object? sender, object e)
    {
        RgbColor start = _current ?? RgbColor.TryParse(TabColorValidator.DefaultAccentHex)!.Value;
        _isUpdating = true;
        Picker.Color = Color.FromArgb(255, start.R, start.G, start.B);
        _isUpdating = false;
    }

    private void OnPickerChanged(ColorPicker sender, ColorChangedEventArgs e)
    {
        if (!_isUpdating) { AccentPicked?.Invoke(new RgbColor(e.NewColor.R, e.NewColor.G, e.NewColor.B).ToHex()); }
    }

    private void OnResetClick(object sender, RoutedEventArgs e) => AccentPicked?.Invoke(null);
}
