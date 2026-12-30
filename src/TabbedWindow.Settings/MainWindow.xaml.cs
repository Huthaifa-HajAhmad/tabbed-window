using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TabbedWindow.Core;
using WinRT.Interop;

namespace TabbedWindow.Settings;

public sealed partial class MainWindow : Window
{
    private const int StartWidth = 1000, StartHeight = 760, SmallestWidth = 640, SmallestHeight = 480;
    private readonly SettingsController _controller;
    private bool _isClosing;

    public MainWindow(SettingsController controller, string initialPage)
    {
        _controller = controller;
        InitializeComponent();
        // WinUI does not use the program file's own icon for the title bar and taskbar.
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "icon.ico"));
        SetSizes();
        _controller.StateChanged += ShowState;
        Closed += (_, _) => _controller.StateChanged -= ShowState;
        AppWindow.Closing += OnClosing;

        // This loads the settings file before the first page opens, so the page never starts from default values.
        _ = _controller.RefreshAsync();
        ApplyColorMode();
        SelectPage(initialPage);
    }

    public void SelectPage(string pageTag) =>
        NavView.SelectedItem = NavView.MenuItems.Concat(NavView.FooterMenuItems).OfType<NavigationViewItem>()
            .FirstOrDefault(item => (string)item.Tag == pageTag) ?? NavView.MenuItems[0];

    // The program ends with its window. The window disappears at once, but it closes only after the last edit is saved.
    private async void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        args.Cancel = true;
        if (_isClosing) { return; }
        _isClosing = true;
        AppWindow.Hide();
        (ContentFrame.Content as ControllerPage)?.SavePendingEdits();
        await _controller.FinishSavingAsync();
        Close();
    }

    private void SetSizes()
    {
        // AppWindow counts real pixels, so the sizes must grow with the Windows display scaling.
        double scale = NativeWindow.GetScale(WindowNative.GetWindowHandle(this));
        AppWindow.Resize(new((int)(StartWidth * scale), (int)(StartHeight * scale)));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = (int)(SmallestWidth * scale);
            presenter.PreferredMinimumHeight = (int)(SmallestHeight * scale);
        }
    }

    private void ShowState()
    {
        if (!DispatcherQueue.HasThreadAccess) { _ = DispatcherQueue.TryEnqueue(ShowState); return; }
        ApplyColorMode();
        ShowBanner();
    }

    private void ApplyColorMode()
    {
        (Root.RequestedTheme, AppWindow.TitleBar.PreferredTheme) = _controller.CurrentSettings.Look?.Mode switch
        {
            ColorMode.Light => (ElementTheme.Light, TitleBarTheme.Light),
            ColorMode.Dark => (ElementTheme.Dark, TitleBarTheme.Dark),
            _ => (ElementTheme.Default, TitleBarTheme.UseDefaultAppMode)
        };
    }

    // The banner appears only when there is something to know. A normal connection needs no message.
    private void ShowBanner()
    {
        (InfoBarSeverity severity, string title, string message) = GetBanner();
        StatusBanner.Severity = severity;
        StatusBanner.Title = title;
        StatusBanner.Message = message;
        StatusBanner.IsOpen = title.Length > 0;
    }

    private (InfoBarSeverity Severity, string Title, string Message) GetBanner()
    {
        if (!string.IsNullOrWhiteSpace(_controller.LastError)) { return (InfoBarSeverity.Error, "That did not work", _controller.LastError); }
        if (!_controller.IsConnected)
        {
            return (InfoBarSeverity.Informational, "Tabbed Window is not running", "Your changes are saved and used the next time it starts.");
        }

        return _controller.Warnings.Count > 0
            ? (InfoBarSeverity.Warning, "Please check", string.Join(" ", _controller.Warnings.Take(2)))
            : (InfoBarSeverity.Success, string.Empty, string.Empty);
    }

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItemContainer?.Tag is not string tag) { return; }
        Type page = tag switch
        {
            "welcome" => typeof(WelcomePage),
            "behavior" => typeof(BehaviorPage),
            "rules" => typeof(RulesPage),
            "workspaces" => typeof(WorkspacesPage),
            "status" => typeof(StatusPage),
            "log" => typeof(LogPage),
            _ => typeof(AppearancePage)
        };
        _ = ContentFrame.Navigate(page, _controller);
    }
}
