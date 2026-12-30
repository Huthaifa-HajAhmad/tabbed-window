using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using TabbedWindow.Core;

namespace TabbedWindow.Settings;

public sealed partial class RulesPage : ControllerPage
{
    public RulesPage() => InitializeComponent();

    protected override void ShowState()
    {
        AutoGroupToggle.IsOn = Controller.CurrentSettings.AutoGroupingEnabled;
        ShowRules();
        ShowExclusions();
    }

    private IReadOnlyList<AutoGroupingRule> Rules => Controller.CurrentSettings.AutoGroupingRules ?? [];

    private void ShowRules()
    {
        RulesPanel.Children.Clear();
        foreach (AutoGroupingRule rule in Rules)
        {
            ToggleSwitch toggle = new() { IsOn = rule.Enabled, MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(toggle, $"Use rule {rule.Name}");
            toggle.Toggled += async (_, _) => await SaveRulesAsync(Rules.Select(r => r.Id == rule.Id ? r with { Enabled = toggle.IsOn } : r));
            Button delete = new() { Content = "Delete", VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(delete, $"Delete rule {rule.Name}");
            delete.Click += async (_, _) => await SaveRulesAsync(Rules.Where(r => r.Id != rule.Id));

            RulesPanel.Children.Add(new SettingRow
            {
                Header = rule.Name,
                Description = Describe(rule),
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { toggle, delete } }
            });
        }
    }

    private static string Describe(AutoGroupingRule rule)
    {
        List<string> conditions = [];
        if (rule.ProcessName is { } app) { conditions.Add($"App is {app}"); }
        if (rule.TitleContains is { } title) { conditions.Add($"title contains “{title}”"); }
        return string.Join(" and ", conditions);
    }

    private void ShowExclusions()
    {
        ExclusionsPanel.Children.Clear();
        foreach (string app in Controller.CurrentSettings.ExcludedProcesses)
        {
            Button remove = new() { Content = "Remove" };
            AutomationProperties.SetName(remove, $"Remove {app} from the excluded apps");
            remove.Click += async (_, _) => await SaveExclusionsAsync(
                [.. Controller.CurrentSettings.ExcludedProcesses.Where(p => !p.Equals(app, StringComparison.OrdinalIgnoreCase))]);
            ExclusionsPanel.Children.Add(new SettingRow { Header = app, MinHeight = 0, Content = remove });
        }
    }

    private Task SaveRulesAsync(IEnumerable<AutoGroupingRule> rules) =>
        Controller.ApplySettingsAsync(Controller.CurrentSettings with { AutoGroupingRules = [.. rules] });

    private Task SaveExclusionsAsync(IReadOnlyList<string> apps) =>
        Controller.ApplySettingsAsync(Controller.CurrentSettings with { ExcludedProcesses = apps });

    private async void OnAddExclusionClick(object sender, RoutedEventArgs e)
    {
        if (ProcessExclusionMatcher.NormalizeEntry(AddExclusionBox.Text) is not { } entry) { return; }
        AddExclusionBox.Text = string.Empty;
        await SaveExclusionsAsync([.. Controller.CurrentSettings.ExcludedProcesses, entry]);
    }

    private async void OnResetExclusionsClick(object sender, RoutedEventArgs e) =>
        await SaveExclusionsAsync(ProcessExclusionMatcher.DefaultExcludedProcesses);

    private async void OnAutoGroupToggled(object sender, RoutedEventArgs e)
    {
        if (IsLoading) { return; }
        await Controller.ApplySettingsAsync(Controller.CurrentSettings with { AutoGroupingEnabled = AutoGroupToggle.IsOn });
    }

    private async void OnAddRuleClick(object sender, RoutedEventArgs e)
    {
        string? app = ProcessExclusionMatcher.NormalizeEntry(RuleProcBox.Text);
        string? title = string.IsNullOrWhiteSpace(RuleTitleBox.Text) ? null : RuleTitleBox.Text.Trim();
        if (app is null && title is null) { return; }
        string name = string.IsNullOrWhiteSpace(RuleNameBox.Text) ? (app ?? title!) : RuleNameBox.Text.Trim();
        RuleNameBox.Text = RuleProcBox.Text = RuleTitleBox.Text = string.Empty;
        await SaveRulesAsync(Rules.Append(new AutoGroupingRule(Guid.NewGuid(), name, true, app, title)));
    }
}
