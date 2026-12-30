using System.Text.RegularExpressions;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;

namespace TabbedWindow.Settings;

public partial class App : Application
{
    private MainWindow? _window;

    public SettingsLaunchOptions LaunchOptions { get; }
    public SettingsController Controller { get; }
    public static MainWindow? CurrentWindow => (Current as App)?._window;

    public App()
    {
        string[] args = Environment.GetCommandLineArgs();
        LaunchOptions = SettingsLaunchOptions.Parse(args.Length > 1 ? args[1..] : []);
        Controller = new SettingsController(LaunchOptions);
        InitializeComponent();
    }

    protected override async void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
    {
        if (LaunchOptions.SmokeTestExitMs <= 0 && await TryUseOpenWindowAsync())
        {
            Exit();
            return;
        }

        _window = new MainWindow(Controller, LaunchOptions.InitialPage);
        _window.Activate();

        if (LaunchOptions.SmokeTestExitMs > 0)
        {
            _ = RunSmokeExitAsync(LaunchOptions.SmokeTestExitMs);
        }
    }

    // There is one Settings window for each settings file. A second start hands its page to the open window and ends.
    private async Task<bool> TryUseOpenWindowAsync()
    {
        AppInstance owner = AppInstance.FindOrRegisterForKey(Path.GetFullPath(Controller.SettingsFilePath).ToUpperInvariant());
        if (!owner.IsCurrent)
        {
            await owner.RedirectActivationToAsync(AppInstance.GetCurrent().GetActivatedEventArgs());
            NativeWindow.BringToFront(owner.ProcessId);
            return true;
        }

        DispatcherQueue ui = DispatcherQueue.GetForCurrentThread();
        owner.Activated += (_, activation) => ui.TryEnqueue(() => ShowRequestedPage((activation.Data as ILaunchActivatedEventArgs)?.Arguments));
        return false;
    }

    private void ShowRequestedPage(string? commandLine)
    {
        if (PageOption().Match(commandLine ?? string.Empty) is { Success: true } page) { _window?.SelectPage(page.Groups[1].Value.ToLowerInvariant()); }
    }

    [GeneratedRegex(@"--page\s+""?(\w+)")]
    private static partial Regex PageOption();

    private async Task RunSmokeExitAsync(int delayMs)
    {
        await Controller.RefreshAsync();
        await Task.Delay(delayMs);
        _window?.Close();
        Exit();
    }
}
