using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.UI;
using WindowsTabber.Core;

namespace WindowsTabber.Settings;

public sealed partial class AppearancePage : Page, IDisposable
{
    private SettingsController? _controller;
    private CancellationTokenSource? _sliderDebounceCts;
    private bool _loading;

    public AppearancePage() => InitializeComponent();

    public void Dispose()
    {
        _sliderDebounceCts?.Cancel();
        _sliderDebounceCts?.Dispose();
        _sliderDebounceCts = null;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _controller = e.Parameter as SettingsController;
        if (_controller is null) { return; }
        _controller.StateChanged += SyncFromController;
        SyncFromController();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        if (_controller is not null) { _controller.StateChanged -= SyncFromController; }
        Dispose();
    }

    private void SyncFromController()
    {
        if (!DispatcherQueue.HasThreadAccess) { _ = DispatcherQueue.TryEnqueue(SyncFromController); return; }
        if (_controller is null) { return; }
        _loading = true;
        try
        {
            AppSettings s = _controller.CurrentSettings;
            SelectByTag(BackdropCombo, s.BackdropTier.ToString());
            SelectByTag(StyleCombo, s.TabStyle.ToString());
            TintSlider.Value = s.TintOpacityPercent;
            GapSlider.Value = s.StripGapDips;
            AccentBox.Text = s.AccentColorHex ?? string.Empty;
            HoverPreviewToggle.IsOn = s.HoverPreviewsEnabled;
            UpdatePreview(s);
        }
        finally { _loading = false; }
    }

    private void OnSettingChanged(object sender, RoutedEventArgs e)
    {
        if (!_loading) { _ = PushChangesAsync(); }
    }

    private void OnSliderChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loading || _controller is null) { return; }
        AppSettings next = BuildSettingsFromUi();
        UpdatePreview(next);
        _ = DebouncedApplyAsync(next);
    }

    private async Task DebouncedApplyAsync(AppSettings next)
    {
        _sliderDebounceCts?.Cancel();
        _sliderDebounceCts?.Dispose();
        CancellationTokenSource cts = new();
        _sliderDebounceCts = cts;
        try
        {
            await Task.Delay(100, cts.Token);
            if (_controller is not null && !cts.Token.IsCancellationRequested)
            {
                await _controller.ApplySettingsAsync(next);
            }
        }
        catch (OperationCanceledException) { }
    }

    private AppSettings BuildSettingsFromUi()
    {
        BackdropTier tier = Enum.TryParse((BackdropCombo.SelectedItem as ComboBoxItem)?.Tag as string, out BackdropTier bt) ? bt : BackdropTier.SystemTransient;
        TabStripStyle style = Enum.TryParse((StyleCombo.SelectedItem as ComboBoxItem)?.Tag as string, out TabStripStyle st) ? st : TabStripStyle.Pill;
        string? accent = string.IsNullOrWhiteSpace(AccentBox.Text) ? null : AccentBox.Text.Trim();
        return _controller!.CurrentSettings with
        {
            BackdropTier = tier,
            TabStyle = style,
            TintOpacityPercent = (int)Math.Round(TintSlider.Value),
            StripGapDips = (int)Math.Round(GapSlider.Value),
            AccentColorHex = accent,
            HoverPreviewsEnabled = HoverPreviewToggle.IsOn
        };
    }

    private void OnApplyAccentClick(object sender, RoutedEventArgs e)
    {
        if (!_loading) { _ = PushChangesAsync(); }
    }

    private void OnResetAccentClick(object sender, RoutedEventArgs e)
    {
        AccentBox.Text = string.Empty;
        if (!_loading) { _ = PushChangesAsync(); }
    }

    private async Task PushChangesAsync()
    {
        if (_controller is null) { return; }
        string? rawAccent = string.IsNullOrWhiteSpace(AccentBox.Text) ? null : AccentBox.Text.Trim();
        bool validHex = rawAccent is null || TabColorValidator.TryNormalizeHex(rawAccent, out _);
        AccentValidationText.Text = validHex ? string.Empty : "Enter a 6-digit hex color like #2563EB.";
        AccentValidationText.Visibility = validHex ? Visibility.Collapsed : Visibility.Visible;
        if (!validHex) { return; }

        AppSettings next = BuildSettingsFromUi();
        UpdatePreview(next);
        await _controller.ApplySettingsAsync(next);
    }

    private void UpdatePreview(AppSettings s)
    {
        bool highContrast = new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
        if (highContrast)
        {
            PreviewBackdrop.Background = (Brush)Application.Current.Resources["SystemColorWindowColorBrush"];
            PreviewActiveTab.Background = (Brush)Application.Current.Resources["SystemColorHighlightColorBrush"];
            PreviewActiveTab.BorderBrush = (Brush)Application.Current.Resources["SystemColorHighlightTextColorBrush"];
            PreviewActiveText.Foreground = (Brush)Application.Current.Resources["SystemColorHighlightTextColorBrush"];
            Brush hcText = (Brush)Application.Current.Resources["SystemColorWindowTextColorBrush"];
            PreviewAccentDot.Fill = hcText; PreviewRuleDot.Fill = hcText; PreviewUnderline.Background = hcText;
        }
        else
        {
            bool dark = ActualTheme == ElementTheme.Dark;
            byte alpha = (byte)Math.Clamp((int)Math.Round(70 + (1.85 * s.TintOpacityPercent)), 0, 255);
            PreviewBackdrop.Background = new SolidColorBrush(dark ? Color.FromArgb(alpha, 32, 32, 36) : Color.FromArgb(alpha, 235, 235, 240));
            PreviewActiveTab.Background = new SolidColorBrush(dark ? Color.FromArgb(225, 58, 58, 64) : Color.FromArgb(230, 255, 255, 255));
            PreviewActiveTab.BorderBrush = new SolidColorBrush(dark ? Color.FromArgb(32, 255, 255, 255) : Color.FromArgb(24, 0, 0, 0));
            PreviewActiveText.Foreground = new SolidColorBrush(dark ? Color.FromArgb(255, 247, 247, 251) : Color.FromArgb(255, 24, 24, 27));
            Color accent = TabColorValidator.TryParseRgb(s.AccentColorHex, out byte r, out byte g, out byte b)
                ? Color.FromArgb(255, r, g, b)
                : Color.FromArgb(255, 124, 58, 237);
            SolidColorBrush accentBrush = new(accent);
            PreviewAccentDot.Fill = accentBrush; PreviewRuleDot.Fill = accentBrush; PreviewUnderline.Background = accentBrush;
        }

        PreviewBackdrop.Height = s.TabStyle == TabStripStyle.Compact ? 34 : 44;
        PreviewActiveTab.Height = s.TabStyle == TabStripStyle.Compact ? 24 : 28;
        PreviewPinned.Height = PreviewActiveTab.Height;
        PreviewUnderline.Visibility = s.TabStyle == TabStripStyle.Underlined ? Visibility.Visible : Visibility.Collapsed;
        PreviewActiveTab.BorderThickness = s.TabStyle == TabStripStyle.Underlined ? new Thickness(0) : new Thickness(1);
        PreviewCaption.Text = $"{s.BackdropTier} · {s.TabStyle} ({StripGeometry.GetStripHeightDips(s.TabStyle)} DIP) · {s.TintOpacityPercent}% tint · {s.StripGapDips} DIP gap";
    }

    private static void SelectByTag(ComboBox combo, string tag)
    {
        foreach (object item in combo.Items)
        {
            if (item is ComboBoxItem cbi && cbi.Tag as string == tag)
            {
                combo.SelectedItem = cbi;
                return;
            }
        }

        if (combo.Items.Count > 0) { combo.SelectedIndex = 0; }
    }
}
