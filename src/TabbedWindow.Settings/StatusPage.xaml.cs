using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using TabbedWindow.Core;

namespace TabbedWindow.Settings;

public sealed partial class StatusPage : ControllerPage
{
    public StatusPage() => InitializeComponent();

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
        UpdateRow.Description = isAvailable
            ? "Download the installer from the release page and run it. Your settings stay."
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
        UpdateRow.Description = "Checking…";
        await Controller.CheckForUpdatesAsync();
        CheckUpdatesButton.IsEnabled = true;
    }

    private async void OnRefreshClick(object sender, RoutedEventArgs e) => await Controller.RefreshAsync();
    private async void OnExportDiagnosticsClick(object sender, RoutedEventArgs e) => await Controller.ExportDiagnosticsAsync(IncludeTitlesToggle.IsOn);
    private void OnDownloadClick(object sender, RoutedEventArgs e) => Controller.OpenDownloadPage();
    private void OnOpenDiagnosticsFolderClick(object sender, RoutedEventArgs e) => Controller.OpenDiagnosticsFolder();
}
