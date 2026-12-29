using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using WindowsTabber.Core;

namespace WindowsTabber.Settings;

public sealed partial class StatusPage : Page
{
    private SettingsController? _controller;

    public StatusPage() => InitializeComponent();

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
        WarningsPanel.Children.Clear();
        GroupsPanel.Children.Clear();

        foreach (string warning in _controller.Warnings)
        {
            WarningsPanel.Children.Add(new TextBlock { Text = $"Warning: {warning}", TextWrapping = TextWrapping.Wrap });
        }

        if (_controller.AgentStatus is not { } status)
        {
            SummaryText.Text = $"Version {SettingsController.AppVersion} · Agent offline · Start with Windows: {(_controller.StartWithWindows ? "On" : "Off")} · Settings: {_controller.SettingsFilePath}";
        }
        else
        {
            SummaryText.Text = $"Version {status.AppVersion} · Agent PID {status.AgentPid} · {(status.IsPaused ? "Paused" : "Active")} · {status.ActiveGroupCount} groups · Start with Windows: {(_controller.StartWithWindows ? "On" : "Off")}";
        }

        CrashText.Text = _controller.LastCrashSummary is { } crash
            ? $"Last local crash log: {crash}"
            : "Local crash logs: none recorded.";
        UpdateStatusText.Text = _controller.LastUpdateCheck?.Message ?? "Manual check only (no automatic network requests unless enabled in Behavior).";
        DiagnosticsStatusText.Text = _controller.LastDiagnosticsZipPath is { } zip ? $"Last exported bundle: {zip}" : string.Empty;
        if (_controller.AgentStatus is not { } activeStatus) { return; }
        foreach (ActiveGroupSummary group in activeStatus.Groups)
        {
            StackPanel card = new() { Spacing = 6 };
            Grid header = new();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(new TextBlock { Text = $"Group ({group.Tabs.Count} tabs · {group.DisplayMode})", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
            Button ungroup = new() { Content = "Ungroup", Tag = group.GroupId };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ungroup, $"Ungroup group with {group.Tabs.Count} tabs");
            ungroup.Click += OnUngroupClick;
            Grid.SetColumn(ungroup, 1);
            header.Children.Add(ungroup);
            card.Children.Add(header);

            foreach (ActiveTabSummary tab in group.Tabs)
            {
                List<string> tags = [tab.ProcessName];
                if (tab.IsActive) { tags.Add("Active"); }
                if (tab.IsPinned) { tags.Add("Pinned"); }
                if (tab.IsUnresponsive) { tags.Add("Not responding"); }
                if (!string.IsNullOrWhiteSpace(tab.AutoGroupedRuleName)) { tags.Add($"Rule: {tab.AutoGroupedRuleName}"); }

                StackPanel tabRow = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
                tabRow.Children.Add(new TextBlock { Text = $"• {tab.DisplayTitle} ({string.Join(", ", tags)})", VerticalAlignment = VerticalAlignment.Center });
                if (tab.AutoGroupedRuleId is { } rid)
                {
                    Button disable = new() { Content = "Disable Rule", Tag = rid };
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(disable, $"Disable auto-grouping rule {tab.AutoGroupedRuleName}");
                    disable.Click += OnDisableRuleClick;
                    tabRow.Children.Add(disable);
                }

                card.Children.Add(tabRow);
            }

            GroupsPanel.Children.Add(new Border
            {
                Padding = new Thickness(12),
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"],
                Child = card
            });
        }
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) { if (_controller is not null) { await _controller.RefreshAsync(); } }
    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e) { if (_controller is not null) { await _controller.CheckForUpdatesAsync(); } }
    private async void OnExportDiagnosticsClick(object sender, RoutedEventArgs e) { if (_controller is not null) { await _controller.ExportDiagnosticsAsync(IncludeTitlesCheckBox.IsChecked == true); } }
    private void OnOpenDiagnosticsFolderClick(object sender, RoutedEventArgs e) => SettingsController.OpenDiagnosticsFolder();
    private async void OnUngroupClick(object sender, RoutedEventArgs e) { if (_controller is not null && (sender as Button)?.Tag is Guid id) { await _controller.UngroupGroupAsync(id); } }
    private async void OnDisableRuleClick(object sender, RoutedEventArgs e) { if (_controller is not null && (sender as Button)?.Tag is Guid rid) { await _controller.DisableRuleAsync(rid); } }
}
