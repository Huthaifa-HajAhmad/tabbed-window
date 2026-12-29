using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using WindowsTabber.Core;

namespace WindowsTabber.Settings;

public sealed partial class WorkspacesPage : Page
{
    private SettingsController? _controller;
    private WorkspaceRestorePlan? _activePlan;
    private readonly Dictionary<int, CheckBox> _launchCheckboxes = [];

    public WorkspacesPage() => InitializeComponent();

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
        WorkspacesList.Items.Clear();
        foreach (WorkspaceDefinition ws in _controller.Workspaces.Workspaces)
        {
            Grid row = new() { Padding = new Thickness(0, 6, 0, 6), ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBlock title = new() { Text = $"{ws.Name} ({ws.Entries.Count} tabs)", VerticalAlignment = VerticalAlignment.Center };
            Button previewBtn = new() { Content = "Preview Restore", Tag = ws.Id };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(previewBtn, $"Preview restore for workspace {ws.Name}");
            previewBtn.Click += OnPreviewClick;
            Button deleteBtn = new() { Content = "Delete", Tag = ws.Id };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(deleteBtn, $"Delete workspace {ws.Name}");
            deleteBtn.Click += OnDeleteClick;

            Grid.SetColumn(previewBtn, 1);
            Grid.SetColumn(deleteBtn, 2);
            row.Children.Add(title);
            row.Children.Add(previewBtn);
            row.Children.Add(deleteBtn);
            WorkspacesList.Items.Add(row);
        }
    }

    private async void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (_controller is null) { return; }
        await _controller.SaveActiveWorkspaceAsync(WorkspaceNameBox.Text);
        WorkspaceNameBox.Text = string.Empty;
    }

    private async void OnPreviewClick(object sender, RoutedEventArgs e)
    {
        if (_controller is null || (sender as Button)?.Tag is not Guid id) { return; }
        WorkspaceRestorePlan? plan = await _controller.PreviewWorkspaceRestoreAsync(id);
        if (plan is null) { return; }
        _activePlan = plan;
        _launchCheckboxes.Clear();
        PreviewEntriesPanel.Children.Clear();
        PreviewHeading.Text = $"Restore Preview — {plan.WorkspaceName}";

        foreach (WorkspaceRestoreEntryPlan ep in plan.Entries)
        {
            string title = ep.Entry.CustomTitle ?? ep.Entry.TitleHint ?? ep.Entry.ProcessName;
            string detail = $"{title} ({ep.Entry.ProcessName}) — {ep.Reason}";
            if (ep.Status == WorkspaceRestoreEntryStatus.MissingLaunchable)
            {
                CheckBox cb = new() { Content = $"Launch: {detail}", IsChecked = ep.DefaultCheckedToLaunch };
                _launchCheckboxes[ep.EntryIndex] = cb;
                PreviewEntriesPanel.Children.Add(cb);
            }
            else
            {
                string prefix = ep.Status == WorkspaceRestoreEntryStatus.MatchedOpen ? "Matched:" : "Skipped:";
                PreviewEntriesPanel.Children.Add(new TextBlock { Text = $"{prefix} {detail}" });
            }
        }

        PreviewCard.Visibility = Visibility.Visible;
    }

    private async void OnConfirmRestoreClick(object sender, RoutedEventArgs e)
    {
        if (_controller is null || _activePlan is null) { return; }
        List<int> selected = [.. _launchCheckboxes.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key)];
        await _controller.RestoreWorkspaceAsync(_activePlan.WorkspaceId, selected);
        PreviewCard.Visibility = Visibility.Collapsed;
        _activePlan = null;
    }

    private void OnCancelPreviewClick(object sender, RoutedEventArgs e)
    {
        PreviewCard.Visibility = Visibility.Collapsed;
        _activePlan = null;
    }

    private async void OnDeleteClick(object sender, RoutedEventArgs e)
    {
        if (_controller is null || (sender as Button)?.Tag is not Guid id) { return; }
        await _controller.DeleteWorkspaceAsync(id);
    }
}
