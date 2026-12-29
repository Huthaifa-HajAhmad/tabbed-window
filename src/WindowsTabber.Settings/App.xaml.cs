using Microsoft.UI.Xaml;

namespace WindowsTabber.Settings;

public partial class App : Application, IDisposable
{
    private const string SingleInstanceMutexName = @"Local\WindowsTabber.Settings.SingleInstance";
    private Mutex? _instanceMutex;
    private MainWindow? _window;
    private bool _disposed;

    public SettingsLaunchOptions LaunchOptions { get; }
    public SettingsController Controller { get; }

    public App()
    {
        string[] args = Environment.GetCommandLineArgs();
        LaunchOptions = SettingsLaunchOptions.Parse(args.Length > 1 ? args[1..] : []);
        Controller = new SettingsController(LaunchOptions);
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        if (LaunchOptions.SmokeTestExitMs <= 0)
        {
            _instanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
            if (!createdNew)
            {
                Exit();
                return;
            }
        }

        _window = new MainWindow(Controller, LaunchOptions.InitialPage);
        _window.Closed += (_, _) => Dispose();
        _window.Activate();

        if (LaunchOptions.SmokeTestExitMs > 0)
        {
            _ = RunSmokeExitAsync(LaunchOptions.SmokeTestExitMs);
        }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _instanceMutex?.Dispose();
        _instanceMutex = null;
        GC.SuppressFinalize(this);
    }

    private async Task RunSmokeExitAsync(int delayMs)
    {
        await Controller.RefreshAsync();
        await Task.Delay(delayMs);
        _window?.Close();
        Exit();
    }
}
