using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using TabbedWindow.Core;

namespace TabbedWindow.Settings;

public sealed partial class WorkspacesPage : ControllerPage
{
    private readonly Dictionary<int, CheckBox> _launchCheckboxes = [];
    private WorkspaceRestorePlan? _activePlan;

    public WorkspacesPage() => InitializeComponent();

    protected override void ShowState()
    {
        IReadOnlyList<WorkspaceDefinition> saved = Controller.Workspaces.Workspaces;
        EmptyCard.Visibility = saved.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.IsEnabled = Controller.IsConnected;
        WorkspacesPanel.Children.Clear();
        foreach (WorkspaceDefinition workspace in saved) { WorkspacesPanel.Children.Add(CreateRow(workspace)); }
    }

    private SettingRow CreateRow(WorkspaceDefinition workspace)
    {
        Button open = new() { Content = "Open…", IsEnabled = Controller.IsConnected };
        AutomationProperties.SetName(open, $"Open workspace {workspace.Name}");
        open.Click += async (_, _) => await ShowRestorePlanAsync(workspace.Id);
        Button delete = new() { Content = "Delete" };
        AutomationProperties.SetName(delete, $"Delete workspace {workspace.Name}");
        delete.Click += async (_, _) => await Controller.DeleteWorkspaceAsync(workspace.Id);
        return new SettingRow
        {
            Header = workspace.Name,
            Description = Plural.Of(workspace.Entries.Count, "tab"),
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { open, delete } }
        };
    }

    private async Task ShowRestorePlanAsync(Guid workspaceId)
    {
        if (await Controller.PreviewWorkspaceRestoreAsync(workspaceId) is not { } plan) { return; }
        _activePlan = plan;
        _launchCheckboxes.Clear();
        PreviewEntriesPanel.Children.Clear();
        PreviewHeading.Text = $"Open “{plan.WorkspaceName}”";
        foreach (WorkspaceRestoreEntryPlan entry in plan.Entries) { PreviewEntriesPanel.Children.Add(CreatePlanEntry(entry)); }
        PreviewCard.Visibility = Visibility.Visible;
        PreviewCard.StartBringIntoView();
    }

    private FrameworkElement CreatePlanEntry(WorkspaceRestoreEntryPlan plan)
    {
        string title = plan.Entry.CustomTitle ?? plan.Entry.TitleHint ?? plan.Entry.ProcessName;
        if (plan.Status == WorkspaceRestoreEntryStatus.MissingLaunchable)
        {
            CheckBox launch = new() { Content = $"Start {title} ({plan.Entry.ProcessName})", IsChecked = plan.DefaultCheckedToLaunch };
            _launchCheckboxes[plan.EntryIndex] = launch;
            return launch;
        }

        string text = plan.Status == WorkspaceRestoreEntryStatus.MatchedOpen ? $"Already open: {title}" : $"Not available: {title}. {plan.Reason}";
        return new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        await Controller.SaveActiveWorkspaceAsync(WorkspaceNameBox.Text);
        if (Controller.LastError is null) { WorkspaceNameBox.Text = string.Empty; }
    }

    private async void OnConfirmRestoreClick(object sender, RoutedEventArgs e)
    {
        if (_activePlan is null) { return; }
        List<int> selected = [.. _launchCheckboxes.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key)];
        Guid workspaceId = _activePlan.WorkspaceId;
        ClosePreview();
        await Controller.RestoreWorkspaceAsync(workspaceId, selected);
    }

    private void OnCancelPreviewClick(object sender, RoutedEventArgs e) => ClosePreview();

    private void ClosePreview()
    {
        PreviewCard.Visibility = Visibility.Collapsed;
        _activePlan = null;
    }
}
