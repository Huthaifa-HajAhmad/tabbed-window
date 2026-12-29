using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using WindowsTabber.Core;

namespace WindowsTabber.Settings;

public sealed partial class RulesPage : Page
{
    private SettingsController? _controller;
    private bool _loading;

    public RulesPage() => InitializeComponent();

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
            AutoGroupToggle.IsOn = s.AutoGroupingEnabled;
            RenderExclusions(s.ExcludedProcesses);
            RenderRules(s.AutoGroupingRules ?? []);
        }
        finally { _loading = false; }
    }

    private void RenderExclusions(IReadOnlyList<string> list)
    {
        ExclusionList.Items.Clear();
        foreach (string proc in list)
        {
            bool isDefault = ProcessExclusionMatcher.IsExcluded(proc, ProcessExclusionMatcher.DefaultExcludedProcesses);
            Grid row = new() { Padding = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock label = new() { Text = isDefault ? $"{proc} (default)" : proc, VerticalAlignment = VerticalAlignment.Center };
            Button remove = new() { Content = "Remove", Tag = proc };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(remove, $"Remove {proc} from exclusions");
            remove.Click += OnRemoveExclusionClick;
            Grid.SetColumn(remove, 1);
            row.Children.Add(label);
            row.Children.Add(remove);
            ExclusionList.Items.Add(row);
        }
    }

    private void RenderRules(IReadOnlyList<AutoGroupingRule> rules)
    {
        RulesList.Items.Clear();
        foreach (AutoGroupingRule rule in rules)
        {
            Grid row = new() { Padding = new Thickness(0, 4, 0, 4), ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            ToggleSwitch toggle = new() { IsOn = rule.Enabled, Tag = rule.Id, OnContent = string.Empty, OffContent = string.Empty, MinWidth = 48 };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(toggle, $"Enable rule {rule.Name}");
            toggle.Toggled += OnRuleToggled;
            string cond = string.Join(" · ", new[] { rule.ProcessName, rule.TitleContains is null ? null : $"title contains \"{rule.TitleContains}\"" }.Where(x => !string.IsNullOrEmpty(x)));
            TextBlock text = new() { Text = $"{rule.Name} ({cond})", VerticalAlignment = VerticalAlignment.Center };
            Button delete = new() { Content = "Delete", Tag = rule.Id };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(delete, $"Delete rule {rule.Name}");
            delete.Click += OnDeleteRuleClick;

            Grid.SetColumn(text, 1);
            Grid.SetColumn(delete, 2);
            row.Children.Add(toggle);
            row.Children.Add(text);
            row.Children.Add(delete);
            RulesList.Items.Add(row);
        }
    }

    private async void OnAddExclusionClick(object sender, RoutedEventArgs e)
    {
        if (_controller is null || ProcessExclusionMatcher.NormalizeEntry(AddExclusionBox.Text) is not { } entry) { return; }
        AddExclusionBox.Text = string.Empty;
        List<string> next = [.. _controller.CurrentSettings.ExcludedProcesses, entry];
        await _controller.ApplySettingsAsync(_controller.CurrentSettings with { ExcludedProcesses = next });
    }

    private async void OnRemoveExclusionClick(object sender, RoutedEventArgs e)
    {
        if (_controller is null || (sender as Button)?.Tag is not string proc) { return; }
        List<string> next = [.. _controller.CurrentSettings.ExcludedProcesses.Where(p => !p.Equals(proc, StringComparison.OrdinalIgnoreCase))];
        await _controller.ApplySettingsAsync(_controller.CurrentSettings with { ExcludedProcesses = next });
    }

    private async void OnResetExclusionsClick(object sender, RoutedEventArgs e)
    {
        if (_controller is null) { return; }
        await _controller.ApplySettingsAsync(_controller.CurrentSettings with { ExcludedProcesses = ProcessExclusionMatcher.DefaultExcludedProcesses });
    }

    private async void OnAutoGroupToggled(object sender, RoutedEventArgs e)
    {
        if (_loading || _controller is null) { return; }
        await _controller.ApplySettingsAsync(_controller.CurrentSettings with { AutoGroupingEnabled = AutoGroupToggle.IsOn });
    }

    private async void OnAddRuleClick(object sender, RoutedEventArgs e)
    {
        if (_controller is null) { return; }
        string? proc = ProcessExclusionMatcher.NormalizeEntry(RuleProcBox.Text);
        string? title = string.IsNullOrWhiteSpace(RuleTitleBox.Text) ? null : RuleTitleBox.Text.Trim();
        if (proc is null && title is null) { return; }
        string name = string.IsNullOrWhiteSpace(RuleNameBox.Text) ? (proc ?? title!) : RuleNameBox.Text.Trim();
        AutoGroupingRule added = new(Guid.NewGuid(), name, true, proc, title);
        List<AutoGroupingRule> next = [.. (_controller.CurrentSettings.AutoGroupingRules ?? []), added];
        RuleNameBox.Text = string.Empty; RuleProcBox.Text = string.Empty; RuleTitleBox.Text = string.Empty;
        await _controller.ApplySettingsAsync(_controller.CurrentSettings with { AutoGroupingRules = next });
    }

    private async void OnRuleToggled(object sender, RoutedEventArgs e)
    {
        if (_loading || _controller is null || (sender as ToggleSwitch)?.Tag is not Guid id) { return; }
        bool on = ((ToggleSwitch)sender).IsOn;
        List<AutoGroupingRule> next = [.. (_controller.CurrentSettings.AutoGroupingRules ?? []).Select(r => r.Id == id ? r with { Enabled = on } : r)];
        await _controller.ApplySettingsAsync(_controller.CurrentSettings with { AutoGroupingRules = next });
    }

    private async void OnDeleteRuleClick(object sender, RoutedEventArgs e)
    {
        if (_controller is null || (sender as Button)?.Tag is not Guid id) { return; }
        List<AutoGroupingRule> next = [.. (_controller.CurrentSettings.AutoGroupingRules ?? []).Where(r => r.Id != id)];
        await _controller.ApplySettingsAsync(_controller.CurrentSettings with { AutoGroupingRules = next });
    }
}
