using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using TabbedWindow.Core;

namespace TabbedWindow.Settings;

public sealed partial class AppearancePage : ControllerPage
{
    private readonly DispatcherTimer _applyTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private AppSettings _draft = AppSettings.Default;

    public AppearancePage()
    {
        InitializeComponent();
        Themes.ThemePicked += theme => ChangeLook(look => look with { Theme = theme });
        Accents.AccentPicked += hex => Change(s => s with { AccentColorHex = hex });
        _applyTimer.Tick += (_, _) => ApplyDraft();
        ActualThemeChanged += (_, _) => ShowPreviews();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        SavePendingEdits();
        base.OnNavigatedFrom(e);
    }

    public override void SavePendingEdits()
    {
        if (_applyTimer.IsEnabled) { ApplyDraft(); }
    }

    protected override void ShowState()
    {
        // An answer from the running app must not move a slider that the user is still dragging.
        if (_applyTimer.IsEnabled) { return; }
        _draft = Controller.CurrentSettings;
        TabLook look = DraftLook;
        SelectByTag(ModeCombo, look.Mode);
        SelectByTag(StyleCombo, _draft.TabStyle);
        SelectByTag(BackdropCombo, _draft.BackdropTier);
        SelectByTag(CloseCombo, look.CloseButton);
        TintSlider.Value = _draft.TintOpacityPercent;
        GapSlider.Value = _draft.StripGapDips;
        RadiusSlider.Value = look.CornerRadiusDips;
        WidthSlider.Value = look.MaxTabWidthDips;
        TextSlider.Value = look.TextSizeDips;
        IconsToggle.IsOn = look.ShowIcons;
        HoverPreviewToggle.IsOn = _draft.HoverPreviewsEnabled;
        ShowPreviews();
    }

    private TabLook DraftLook => _draft.Look ?? new TabLook();

    private void ChangeLook(Func<TabLook, TabLook> edit) => Change(s => s with { Look = edit(s.Look ?? new TabLook()) });

    // The preview changes at once. The running app follows after a short pause, so dragging a slider sends few updates.
    private void Change(Func<AppSettings, AppSettings> edit)
    {
        if (IsLoading) { return; }
        AppSettings changed = edit(_draft);
        if (changed == _draft) { return; }
        _draft = changed;
        ShowPreviews();
        _applyTimer.Stop();
        _applyTimer.Start();
    }

    private void ApplyDraft()
    {
        _applyTimer.Stop();
        _ = Controller.ApplySettingsAsync(_draft);
    }

    private void ShowPreviews()
    {
        Preview.Show(_draft);
        Themes.Show(_draft);
        Accents.Show(_draft.AccentColorHex);
        StyleRow.Description = DescribeStyle(_draft.TabStyle);
        bool hasBackground = _draft.TabStyle.HasOwnBackground();
        BackdropRow.Visibility = hasBackground ? Visibility.Visible : Visibility.Collapsed;
        TintRow.Visibility = hasBackground && _draft.BackdropTier != BackdropTier.SolidThemed ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string DescribeStyle(TabStripStyle style) => style switch
    {
        TabStripStyle.Blended => "The strip takes the color of the window's title bar, so both look like one piece.",
        TabStripStyle.Floating => "Separate tabs with no strip behind them.",
        TabStripStyle.Filled => "The active tab is filled with the accent color.",
        TabStripStyle.Outlined => "The active tab has an outline in the accent color.",
        TabStripStyle.Pill => "The active tab is a rounded shape inside the strip.",
        TabStripStyle.Underlined => "A line in the accent color marks the active tab.",
        TabStripStyle.Compact => "Like Pill, but the strip is lower.",
        _ => "The active tab joins the window below it."
    };

    private void OnModeChanged(object sender, SelectionChangedEventArgs e) => ChangeLook(l => l with { Mode = SelectedTag<ColorMode>(ModeCombo) });
    private void OnStyleChanged(object sender, SelectionChangedEventArgs e) => Change(s => s with { TabStyle = SelectedTag<TabStripStyle>(StyleCombo) });
    private void OnBackdropChanged(object sender, SelectionChangedEventArgs e) => Change(s => s with { BackdropTier = SelectedTag<BackdropTier>(BackdropCombo) });
    private void OnCloseChanged(object sender, SelectionChangedEventArgs e) => ChangeLook(l => l with { CloseButton = SelectedTag<CloseButtonVisibility>(CloseCombo) });
    private void OnTintChanged() => Change(s => s with { TintOpacityPercent = TintSlider.Value });
    private void OnGapChanged() => Change(s => s with { StripGapDips = GapSlider.Value });
    private void OnRadiusChanged() => ChangeLook(l => l with { CornerRadiusDips = RadiusSlider.Value });
    private void OnWidthChanged() => ChangeLook(l => l with { MaxTabWidthDips = WidthSlider.Value });
    private void OnTextSizeChanged() => ChangeLook(l => l with { TextSizeDips = TextSlider.Value });
    private void OnIconsToggled(object sender, RoutedEventArgs e) => ChangeLook(l => l with { ShowIcons = IconsToggle.IsOn });
    private void OnHoverPreviewToggled(object sender, RoutedEventArgs e) => Change(s => s with { HoverPreviewsEnabled = HoverPreviewToggle.IsOn });

    private async void OnResetClick(object sender, RoutedEventArgs e)
    {
        _applyTimer.Stop();
        AppSettings defaults = AppSettings.Default;
        await Controller.ApplySettingsAsync(Controller.CurrentSettings with
        {
            TabStyle = defaults.TabStyle,
            BackdropTier = defaults.BackdropTier,
            StripGapDips = defaults.StripGapDips,
            TintOpacityPercent = defaults.TintOpacityPercent,
            AccentColorHex = defaults.AccentColorHex,
            HoverPreviewsEnabled = defaults.HoverPreviewsEnabled,
            Look = defaults.Look
        });
    }
}
