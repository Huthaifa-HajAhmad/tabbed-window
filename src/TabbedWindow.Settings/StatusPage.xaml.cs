using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using TabbedWindow.Core;
using TabbedWindow.Platform;

namespace TabbedWindow.Settings;

public sealed partial class StatusPage : ControllerPage
{
    private readonly bool _canInstall = UpdateInstaller.CanInstall(AppVersionInfo.TrustedPublisher, AppContext.BaseDirectory);
    private string? _installText; // Stays visible when the page shows new data.

    public StatusPage()
    {
        InitializeComponent();
        if (_canInstall) { DownloadButton.Content = "Install update"; }
    }

    protected override void ShowState()
    {
        ShowSummary();
        ShowUpdate();
        ReportFolderRow.Description = GetReportText();

        WarningsPanel.Children.Clear();
        foreach (string warning in Controller.Warnings)
        {
            WarningsPanel.Children.Add(new InfoBar { IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Warning, Message = warning });
        }

        GroupsPanel.Children.Clear();
        IReadOnlyList<ActiveGroupSummary> groups = Controller.AgentStatus?.Groups ?? [];
        if (groups.Count == 0) { GroupsPanel.Children.Add(new SettingRow { Header = "No groups right now", Description = "Groups you make appear here." }); }
        foreach (ActiveGroupSummary group in groups) { GroupsPanel.Children.Add(CreateGroupCard(group)); }
    }

    private void ShowSummary()
    {
        AgentStatusSnapshot? status = Controller.AgentStatus;
        SummaryRow.Header = status switch
        {
            null => "Tabbed Window is not running",
            { IsPaused: true } => "Grouping is paused",
            _ => "Tabbed Window is running"
        };
        string version = $"Version {status?.AppVersion ?? SettingsController.AppVersion}";
        SummaryRow.Description = status is null ? version : $"{version} · {Plural.Of(status.ActiveGroupCount, "group")}";
    }

    private void ShowUpdate()
    {
        UpdateCheckResult? check = Controller.LastUpdateCheck;
        bool isAvailable = check?.UpdateAvailable == true;
        UpdateRow.Header = isAvailable ? $"Version {check!.LatestVersion} is available" : "New versions";
        UpdateRow.Description = _installText is not null ? _installText : isAvailable
            ? _canInstall
                ? "Downloads it, checks its signature and installs it. Tabbed Window restarts, and your settings stay."
                : "Download the installer from the release page and run it. Your settings stay."
            : check?.Message ?? DescribeUpdatePolicy(Controller.CurrentSettings.UpdatePolicy);
        DownloadButton.Visibility = isAvailable ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string DescribeUpdatePolicy(UpdateCheckPolicy policy) => policy == UpdateCheckPolicy.AutoDaily
        ? "Tabbed Window asks GitHub once a day while it runs. You can also check now."
        : "Tabbed Window asks GitHub only when you choose to check.";

    private string GetReportText()
    {
        string saved = Controller.LastDiagnosticsZipPath is { } zip ? $"Saved as {Path.GetFileName(zip)}." : string.Empty;
        string crash = Controller.LastCrashSummary is { } summary ? $"Last crash: {summary}" : "No crashes recorded.";
        return $"{saved} {crash}".Trim();
    }

    private Border CreateGroupCard(ActiveGroupSummary group)
    {
        Button ungroup = new() { Content = "Ungroup" };
        AutomationProperties.SetName(ungroup, $"Ungroup {Plural.Of(group.Tabs.Count, "tab")}");
        ungroup.Click += async (_, _) => await Controller.UngroupGroupAsync(group.GroupId);
        Grid.SetColumn(ungroup, 1);

        Grid header = new() { ColumnDefinitions = { new() { Width = new GridLength(1, GridUnitType.Star) }, new() { Width = GridLength.Auto } } };
        header.Children.Add(new TextBlock { Text = Plural.Of(group.Tabs.Count, "tab"), VerticalAlignment = VerticalAlignment.Center });
        header.Children.Add(ungroup);

        StackPanel card = new() { Spacing = 8, Children = { header } };
        foreach (ActiveTabSummary tab in group.Tabs) { card.Children.Add(CreateTabRow(tab)); }
        return new Border { Style = (Style)Application.Current.Resources["CardStyle"], Child = card };
    }

    private StackPanel CreateTabRow(ActiveTabSummary tab)
    {
        List<string> facts = [tab.ProcessName];
        if (tab.IsActive) { facts.Add("active"); }
        if (tab.IsPinned) { facts.Add("pinned"); }
        if (tab.IsUnresponsive) { facts.Add("not responding"); }
        if (!string.IsNullOrWhiteSpace(tab.AutoGroupedRuleName)) { facts.Add($"grouped by the rule “{tab.AutoGroupedRuleName}”"); }

        StackPanel row = new()
        {
            Children =
            {
                new TextBlock { Text = tab.DisplayTitle, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = string.Join(" · ", facts), Style = (Style)Application.Current.Resources["HintTextStyle"] }
            }
        };
        if (tab.AutoGroupedRuleId is { } ruleId)
        {
            HyperlinkButton disable = new() { Content = "Turn off this rule", Padding = new Thickness(0, 2, 0, 2) };
            AutomationProperties.SetName(disable, $"Turn off rule {tab.AutoGroupedRuleName}");
            disable.Click += async (_, _) => await Controller.DisableRuleAsync(ruleId);
            row.Children.Add(disable);
        }

        return row;
    }

    private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
    {
        CheckUpdatesButton.IsEnabled = false;
        _installText = null;
        UpdateRow.Description = "Checking…";
        await Controller.CheckForUpdatesAsync();
        CheckUpdatesButton.IsEnabled = true;
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await Controller.RefreshAsync();
    private async void OnExportDiagnosticsClick(object sender, RoutedEventArgs e) => await Controller.ExportDiagnosticsAsync(IncludeTitlesToggle.IsOn);

    private async void OnDownloadClick(object sender, RoutedEventArgs e)
    {
        if (!_canInstall || Controller.LastUpdateCheck is not { } update) { Controller.OpenDownloadPage(); return; }
        DownloadButton.IsEnabled = CheckUpdatesButton.IsEnabled = false;
        UpdateRow.Description = _installText = "Downloading…";
        string? error = await new UpdateInstaller(AppVersionInfo.TrustedPublisher!).DownloadAndStartAsync(update);
        DownloadButton.IsEnabled = CheckUpdatesButton.IsEnabled = error is not null;
        UpdateRow.Description = _installText = error is null ? "The installer is running." : $"The update was not installed. {error}";
    }

    private void OnOpenDiagnosticsFolderClick(object sender, RoutedEventArgs e) => Controller.OpenDiagnosticsFolder();
}
