using Microsoft.UI.Xaml;
using TabbedWindow.Core;

namespace TabbedWindow.Settings;

/// <summary>Opens on the first start. It shows how to group two windows, using the person's own shortcuts.</summary>
public sealed partial class WelcomePage : ControllerPage
{
    public WelcomePage()
    {
        InitializeComponent();
        ActualThemeChanged += (_, _) => Preview.Show(Controller.CurrentSettings);
    }

    protected override void ShowState()
    {
        AppSettings settings = Controller.CurrentSettings;
        string hold = settings.GroupingModifier switch
        {
            GroupingModifier.None => "Drag",
            GroupingModifier.CtrlAlt => "Hold Ctrl+Alt and drag",
            GroupingModifier key => $"Hold {key} and drag"
        };
        DragRow.Description = $"{hold} one window by its title bar onto the top edge of another window, then let go.";
        PaletteRow.Description = $"Press {settings.Hotkeys.CommandPalette} to search your tabs and all commands.";
        StartupToggle.IsOn = Controller.StartWithWindows;
        Preview.Show(settings);
    }

    private void OnOpenAppearanceClick(object sender, RoutedEventArgs e) => App.CurrentWindow?.SelectPage("appearance");
    private void OnDoneClick(object sender, RoutedEventArgs e) => App.CurrentWindow?.Close();

    private async void OnStartupToggled(object sender, RoutedEventArgs e)
    {
        if (!IsLoading) { await Controller.SetStartupStateAsync(StartupToggle.IsOn); }
    }
}
