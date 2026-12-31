using TabbedWindow.Core;
using TabbedWindow.Platform;

namespace TabbedWindow.Agent;

/// <summary>Watches the running app and writes what happens into the activity log.</summary>
internal sealed class ActivityRecorder : IDisposable
{
    private const int QuietSettingsMs = 2000;
    private readonly AgentHost _host;
    private readonly ActivityLog _log = new();
    // The name must be known before a window closes, because a closed window cannot be asked anymore.
    private readonly Dictionary<WindowIdentity, string?> _apps = [];
    private bool _wasPaused;
    private int _shortcutsInUse;
    private long _lastSettingsTickMs = -QuietSettingsMs;
    private SettingsAreas _lastSettings;

    public ActivityRecorder(AgentHost host)
    {
        _host = host;
        _wasPaused = host.IsPaused;
        _host.GroupsReduced += OnGroupsReduced;
        _host.StateChanged += OnStateChanged;
        _log.Add(ActivityKind.Started);
    }

    public IReadOnlyList<ActivityEntry> ReadAfter(long id) => _log.ReadAfter(id);

    public void Add(ActivityKind kind) => _log.Add(kind);

    /// <summary>Dragging a slider in Settings sends many changes. They get one line together.</summary>
    public void AddSettingsChanged(SettingsAreas changed, int shortcutsInUse)
    {
        long now = Environment.TickCount64;
        bool isSameEdit = changed == _lastSettings && now - _lastSettingsTickMs < QuietSettingsMs;
        if (changed != SettingsAreas.None)
        {
            if (!isSameEdit) { _log.Add(ActivityKind.SettingsChanged, settings: changed); }
            (_lastSettings, _lastSettingsTickMs) = (changed, now);
        }

        AddShortcutsInUse(shortcutsInUse);
    }

    public void AddShortcutsInUse(int count)
    {
        if (count > 0 && count != _shortcutsInUse) { _log.Add(ActivityKind.ShortcutsInUse, count: count); }
        _shortcutsInUse = count;
    }

    public void Dispose()
    {
        _host.GroupsReduced -= OnGroupsReduced;
        _host.StateChanged -= OnStateChanged;
    }

    private void OnGroupsReduced(AppState before, AppState after, WindowEvent evt)
    {
        IReadOnlyList<ActivityChange> changes = ActivityChanges.Find(before, after, evt);
        if (changes.Count == 0) { return; }
        foreach (TabMember tab in after.Groups.SelectMany(g => g.Members))
        {
            if (!_apps.ContainsKey(tab.Identity)) { _apps[tab.Identity] = WindowEligibilityInspector.TryGetProcessName(tab.Identity.Hwnd); }
        }

        foreach (ActivityChange change in changes)
        {
            _log.Add(change.Kind, change.Window is { } window ? _apps.GetValueOrDefault(window) : null, change.Count);
        }

        foreach (WindowIdentity gone in _apps.Keys.Where(w => after.FindGroupByWindow(w) is null).ToList()) { _apps.Remove(gone); }
    }

    private void OnStateChanged()
    {
        if (_host.IsPaused == _wasPaused) { return; }
        _wasPaused = _host.IsPaused;
        _log.Add(_wasPaused ? ActivityKind.GroupingPaused : ActivityKind.GroupingResumed);
    }
}
