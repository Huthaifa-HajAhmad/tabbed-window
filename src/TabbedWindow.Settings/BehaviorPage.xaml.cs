using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TabbedWindow.Core;

namespace TabbedWindow.Settings;

public sealed partial class BehaviorPage : ControllerPage
{
    public BehaviorPage() => InitializeComponent();

    protected override void ShowState()
    {
        AppSettings s = Controller.CurrentSettings;
        SelectByTag(InactiveModeCombo, s.InactiveMode);
        SelectByTag(ModifierCombo, s.GroupingModifier);
        SelectByTag(UpdatePolicyCombo, s.UpdatePolicy);
        HkPalette.Text = s.Hotkeys.CommandPalette;
        HkGroupWith.Text = s.Hotkeys.GroupWith;
        HkNextTab.Text = s.Hotkeys.NextTab;
        HkPrevTab.Text = s.Hotkeys.PreviousTab;
        HkMoveLeft.Text = s.Hotkeys.MoveTabLeft;
        HkMoveRight.Text = s.Hotkeys.MoveTabRight;
        HkOverflow.Text = s.Hotkeys.ShowOverflow;
        HkDetach.Text = s.Hotkeys.DetachTab;
        HkUngroup.Text = s.Hotkeys.UngroupGroup;
        HkReopen.Text = s.Hotkeys.ReopenGroup;
        StartWithWindowsToggle.IsOn = Controller.StartWithWindows;
        PauseToggle.IsOn = Controller.AgentStatus?.IsPaused == true;
        // Pausing changes the running app only. It is not a saved setting.
        PauseToggle.IsEnabled = Controller.IsConnected;
    }

    private async void OnBehaviorChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoading) { return; }
        await Controller.ApplySettingsAsync(Controller.CurrentSettings with
        {
            InactiveMode = SelectedTag<InactiveWindowMode>(InactiveModeCombo),
            GroupingModifier = SelectedTag<GroupingModifier>(ModifierCombo)
        });
    }

    private async void OnUpdatePolicyChanged(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoading) { return; }
        await Controller.ApplySettingsAsync(Controller.CurrentSettings with { UpdatePolicy = SelectedTag<UpdateCheckPolicy>(UpdatePolicyCombo) });
    }

    private async void OnPauseToggled(object sender, RoutedEventArgs e)
    {
        if (!IsLoading) { await Controller.TogglePauseAsync(); }
    }

    private async void OnStartWithWindowsToggled(object sender, RoutedEventArgs e)
    {
        if (!IsLoading) { await Controller.SetStartupStateAsync(StartWithWindowsToggle.IsOn); }
    }

    private async void OnSaveHotkeysClick(object sender, RoutedEventArgs e)
    {
        HotkeyConfig hotkeys = new(
            NextTab: HkNextTab.Text, PreviousTab: HkPrevTab.Text, MoveTabLeft: HkMoveLeft.Text, MoveTabRight: HkMoveRight.Text,
            GroupWith: HkGroupWith.Text, ShowOverflow: HkOverflow.Text, DetachTab: HkDetach.Text, UngroupGroup: HkUngroup.Text,
            CommandPalette: HkPalette.Text, ReopenGroup: HkReopen.Text);
        await Controller.ApplySettingsAsync(Controller.CurrentSettings with { Hotkeys = hotkeys });
    }

    private async void OnResetHotkeysClick(object sender, RoutedEventArgs e) =>
        await Controller.ApplySettingsAsync(Controller.CurrentSettings with { Hotkeys = HotkeyConfig.Default });

    private async void OnReloadClick(object sender, RoutedEventArgs e) => await Controller.ReloadAsync();
    private async void OnUngroupAllClick(object sender, RoutedEventArgs e) => await Controller.UngroupAllAsync();
    private void OnOpenJsonClick(object sender, RoutedEventArgs e) => Controller.OpenSettingsJson();
}
