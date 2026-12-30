using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace TabbedWindow.Settings;

public sealed partial class MainWindow : Window
{
    private readonly SettingsController _controller;

    public MainWindow(SettingsController controller, string initialPage)
    {
        _controller = controller;
        InitializeComponent();
        // WinUI does not use the program file's own icon for the title bar and taskbar.
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "icon.ico"));
        AppWindow.Resize(new Windows.Graphics.SizeInt32(940, 680));
        _controller.StateChanged += UpdateBanner;
        Closed += (_, _) => _controller.StateChanged -= UpdateBanner;

        SelectPage(initialPage);
        _ = LoadInitialAsync();
    }

    private async Task LoadInitialAsync()
    {
        await _controller.RefreshAsync();
        UpdateBanner();
    }

    private void UpdateBanner()
    {
        if (!DispatcherQueue.HasThreadAccess)
        {
            _ = DispatcherQueue.TryEnqueue(UpdateBanner);
            return;
        }

        if (!string.IsNullOrWhiteSpace(_controller.LastError))
        {
            StatusBanner.Severity = InfoBarSeverity.Error;
            StatusBanner.Title = "Action failed";
            StatusBanner.Message = _controller.LastError;
            return;
        }

        if (!_controller.IsConnected)
        {
            StatusBanner.Severity = InfoBarSeverity.Warning;
            StatusBanner.Title = "Offline mode";
            StatusBanner.Message = "Changes save atomically to settings.json and apply next time Tabbed Window runs.";
            return;
        }

        if (_controller.Warnings.Count > 0)
        {
            StatusBanner.Severity = InfoBarSeverity.Warning;
            StatusBanner.Title = "Connected with warnings";
            StatusBanner.Message = string.Join(" · ", _controller.Warnings.Take(2));
            return;
        }

        int groups = _controller.AgentStatus?.ActiveGroupCount ?? 0;
        bool paused = _controller.AgentStatus?.IsPaused ?? false;
        StatusBanner.Severity = InfoBarSeverity.Success;
        StatusBanner.Title = paused ? "Connected — Paused" : "Connected to Tabbed Window";
        StatusBanner.Message = $"{groups} {(groups == 1 ? "group" : "groups")} active · Live updates enabled.";
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer?.Tag is string tag)
        {
            NavigateToTag(tag);
        }
    }

    private void SelectPage(string pageTag)
    {
        string normalized = pageTag.Trim().ToLowerInvariant();
        foreach (object item in NavView.MenuItems)
        {
            if (item is NavigationViewItem nav && nav.Tag is string t && t == normalized)
            {
                NavView.SelectedItem = nav;
                return;
            }
        }

        NavView.SelectedItem = NavView.MenuItems[0];
    }

    private void NavigateToTag(string tag)
    {
        Type pageType = tag switch
        {
            "behavior" => typeof(BehaviorPage),
            "rules" => typeof(RulesPage),
            "workspaces" => typeof(WorkspacesPage),
            "status" => typeof(StatusPage),
            _ => typeof(AppearancePage)
        };
        _ = ContentFrame.Navigate(pageType, _controller);
    }
}
