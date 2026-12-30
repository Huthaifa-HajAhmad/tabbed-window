using System.Collections.ObjectModel;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Navigation;
using TabbedWindow.Core;
using Windows.ApplicationModel.DataTransfer;

namespace TabbedWindow.Settings;

public sealed record LogLine(string Time, string Text, bool IsProblem)
{
    public static LogLine From(ActivityEntry entry) =>
        new(entry.Time.LocalDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture), entry.Describe(), entry.IsProblem);
}

/// <summary>Shows the activity of the running app. It asks for new lines once per second, but only while this page is open.</summary>
public sealed partial class LogPage : ControllerPage
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly ObservableCollection<LogLine> _lines = [];
    private long _lastId;
    private bool _isReading;

    public LogPage()
    {
        InitializeComponent();
        Lines.ItemsSource = _lines;
        _timer.Tick += async (_, _) => await ReadNewLinesAsync();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);
        _timer.Start();
        await ReadNewLinesAsync();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        _timer.Stop();
        base.OnNavigatedFrom(e);
    }

    private async Task ReadNewLinesAsync()
    {
        if (_isReading) { return; } // A slow answer must not add the same lines twice.
        _isReading = true;
        IpcResponse reply = await Controller.Ipc.SendAsync(new IpcRequest(IpcActions.GetActivity, AfterId: _lastId), timeoutMs: 1200);
        foreach (ActivityEntry entry in reply.Activity ?? [])
        {
            _lines.Insert(0, LogLine.From(entry));
            _lastId = entry.Id;
        }

        while (_lines.Count > ActivityLog.DefaultCapacity) { _lines.RemoveAt(_lines.Count - 1); }
        EmptyText.Text = _lines.Count > 0 ? string.Empty : reply.Ok ? "Nothing has happened yet." : "No connection to Tabbed Window. Start it, or restart it if you just updated.";
        CopyButton.IsEnabled = _lines.Count > 0;
        _isReading = false;
    }

    private void OnCopyClick(object sender, RoutedEventArgs e)
    {
        DataPackage package = new();
        package.SetText(string.Join(Environment.NewLine, _lines.Select(l => $"{l.Time}  {l.Text}")));
        // Windows refuses the text while another app is using the clipboard.
        try { Clipboard.SetContent(package); CopyButton.Content = "Copy all"; }
        catch (System.Runtime.InteropServices.COMException) { CopyButton.Content = "Clipboard is busy, try again"; }
    }
}
