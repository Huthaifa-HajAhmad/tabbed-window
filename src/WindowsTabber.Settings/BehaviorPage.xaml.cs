using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using WindowsTabber.Core;

namespace WindowsTabber.Settings;

public sealed partial class BehaviorPage : Page
{
    private SettingsController? _controller;
    private bool _loading;

    public BehaviorPage() => InitializeComponent();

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
    }

    private void SyncFromController()
    {
        if (!DispatcherQueue.HasThreadAccess) { _ = DispatcherQueue.TryEnqueue(SyncFromController); return; }
        if (_controller is null) { return; }
        _loading = true;
        try
        {
            AppSettings s = _controller.CurrentSettings;
            SelectByTag(InactiveModeCombo, s.InactiveMode.ToString());
            SelectByTag(ModifierCombo, s.GroupingModifier.ToString());
            HkPalette.Text = s.Hotkeys.CommandPalette;
            HkGroupWith.Text = s.Hotkeys.GroupWith;
            HkNextTab.Text = s.Hotkeys.NextTab;
            HkPrevTab.Text = s.Hotkeys.PreviousTab;
            HkMoveLeft.Text = s.Hotkeys.MoveTabLeft;
            HkMoveRight.Text = s.Hotkeys.MoveTabRight;
            HkOverflow.Text = s.Hotkeys.ShowOverflow;
            HkDetach.Text = s.Hotkeys.DetachTab;
            HkUngroup.Text = s.Hotkeys.UngroupGroup;
            SelectByTag(UpdatePolicyCombo, s.UpdatePolicy.ToString());
            StartWithWindowsToggle.IsOn = _controller.StartWithWindows;
            PauseButton.Content = _controller.AgentStatus?.IsPaused == true ? "Resume New Grouping" : "Pause New Grouping";
        }
        finally { _loading = false; }
    }

    private async void OnBehaviorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _controller is null) { return; }
        InactiveWindowMode mode = Enum.TryParse((InactiveModeCombo.SelectedItem as ComboBoxItem)?.Tag as string, out InactiveWindowMode m) ? m : InactiveWindowMode.AlwaysMinimized;
        GroupingModifier mod = Enum.TryParse((ModifierCombo.SelectedItem as ComboBoxItem)?.Tag as string, out GroupingModifier g) ? g : GroupingModifier.Ctrl;
        await _controller.ApplySettingsAsync(_controller.CurrentSettings with { InactiveMode = mode, GroupingModifier = mod });
    }

    private async void OnSaveHotkeysClick(object sender, RoutedEventArgs e)
    {
        if (_controller is null) { return; }
        HotkeyConfig hk = new(HkNextTab.Text, HkPrevTab.Text, HkMoveLeft.Text, HkMoveRight.Text, HkGroupWith.Text, HkOverflow.Text, HkDetach.Text, HkUngroup.Text, HkPalette.Text);
        await _controller.ApplySettingsAsync(_controller.CurrentSettings with { Hotkeys = hk });
    }

    private async void OnResetHotkeysClick(object sender, RoutedEventArgs e)
    {
        if (_controller is null) { return; }
        await _controller.ApplySettingsAsync(_controller.CurrentSettings with { Hotkeys = HotkeyConfig.Default });
    }

    private async void OnTogglePauseClick(object sender, RoutedEventArgs e) { if (_controller is not null) { await _controller.TogglePauseAsync(); } }
    private async void OnStartWithWindowsToggled(object sender, RoutedEventArgs e) { if (!_loading && _controller is not null) { await _controller.SetStartupStateAsync(StartWithWindowsToggle.IsOn); } }
    private async void OnUpdatePolicyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _controller is null) { return; }
        UpdateCheckPolicy policy = Enum.TryParse((UpdatePolicyCombo.SelectedItem as ComboBoxItem)?.Tag as string, out UpdateCheckPolicy p) ? p : UpdateCheckPolicy.Manual;
        await _controller.ApplySettingsAsync(_controller.CurrentSettings with { UpdatePolicy = policy });
    }
    private async void OnReloadClick(object sender, RoutedEventArgs e) { if (_controller is not null) { await _controller.ReloadAsync(); } }
    private async void OnUngroupAllClick(object sender, RoutedEventArgs e) { if (_controller is not null) { await _controller.UngroupAllAsync(); } }
    private void OnOpenJsonClick(object sender, RoutedEventArgs e) => _controller?.OpenSettingsJson();

    private static void SelectByTag(ComboBox combo, string tag)
    {
        foreach (object item in combo.Items)
        {
            if (item is ComboBoxItem cbi && cbi.Tag as string == tag) { combo.SelectedItem = cbi; return; }
        }
        if (combo.Items.Count > 0) { combo.SelectedIndex = 0; }
    }
}
