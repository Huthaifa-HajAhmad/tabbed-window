using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace TabbedWindow.Settings;

/// <summary>
/// Base for all pages. It shows the controller's current state when the page opens
/// and again after every change.
/// </summary>
public partial class ControllerPage : Page
{
    /// <summary>True until the page has filled its own controls. Change events before that are not user edits.</summary>
    protected bool IsLoading { get; private set; } = true;

    // MainWindow always passes the controller when it opens a page.
    protected SettingsController Controller { get; private set; } = null!;

    protected virtual void ShowState() { }

    /// <summary>Hands edits that still wait on the page to the controller. The window calls it before it closes.</summary>
    public virtual void SavePendingEdits() { }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        Controller = (SettingsController)e.Parameter;
        Controller.StateChanged += Refresh;
        Refresh();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        Controller.StateChanged -= Refresh;
    }

    protected static void SelectByTag<T>(ComboBox combo, T value) where T : struct, Enum =>
        combo.SelectedItem = combo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == value.ToString());

    protected static T SelectedTag<T>(ComboBox combo) where T : struct, Enum =>
        combo.SelectedItem is ComboBoxItem item ? Enum.Parse<T>((string)item.Tag) : default;

    private void Refresh()
    {
        if (!DispatcherQueue.HasThreadAccess) { _ = DispatcherQueue.TryEnqueue(Refresh); return; }
        IsLoading = true;
        ShowState();
        IsLoading = false;
    }
}
