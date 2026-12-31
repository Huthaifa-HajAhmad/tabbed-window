namespace TabbedWindow.Core;

/// <summary>Everything that the activity log can say. There is no way to add free text.</summary>
public enum ActivityKind
{
    Started,
    GroupCreated,
    GroupRestored,
    GroupEnded,
    TabAdded,
    TabAddedByRule,
    TabRemoved,
    TabSwitched,
    WindowClosed,
    SwitchFailed,
    StoppedResponding,
    RespondingAgain,
    GroupingPaused,
    GroupingResumed,
    SettingsChanged,
    SettingsFileInvalid,
    ShortcutsInUse,
    ReportSaved,
    ReportFailed
}

/// <summary>
/// One line of the activity log. It must never hold window titles, folder paths, rule names, workspace
/// names or typed text, so <see cref="App"/> (a file name such as "code.exe") is its only text field.
/// </summary>
public sealed record ActivityEntry(long Id, DateTimeOffset Time, ActivityKind Kind, string? App = null, int? Count = null, SettingsAreas? Settings = null)
{
    public bool IsProblem => Kind is ActivityKind.SwitchFailed or ActivityKind.StoppedResponding
        or ActivityKind.SettingsFileInvalid or ActivityKind.ShortcutsInUse or ActivityKind.ReportFailed;

    public string Describe()
    {
        string app = App ?? "A window", tabs = Plural.Of(Count ?? 0, "tab");
        return Kind switch
        {
            ActivityKind.Started => "Tabbed Window started.",
            ActivityKind.GroupCreated => $"New group with {tabs}.",
            ActivityKind.GroupRestored => $"Brought back a group with {tabs}.",
            ActivityKind.GroupEnded => $"Ended a group with {tabs}.",
            ActivityKind.TabAdded => $"{app} joined a group, now {tabs}.",
            ActivityKind.TabAddedByRule => $"{app} joined a group because of a rule, now {tabs}.",
            ActivityKind.TabRemoved => $"{app} left a group.",
            ActivityKind.TabSwitched => $"Switched to {app}.",
            ActivityKind.WindowClosed => $"{app} closed its window.",
            ActivityKind.SwitchFailed => $"{app} did not come to the front.",
            ActivityKind.StoppedResponding => $"{app} is not responding.",
            ActivityKind.RespondingAgain => $"{app} is responding again.",
            ActivityKind.GroupingPaused => "Grouping was paused.",
            ActivityKind.GroupingResumed => "Grouping was resumed.",
            ActivityKind.SettingsChanged => Settings is { } areas ? $"Changed settings: {SettingsChanges.Describe(areas)}." : "New settings are in use.",
            ActivityKind.SettingsFileInvalid => "The settings file could not be read.",
            ActivityKind.ShortcutsInUse => $"Shortcuts already used by another app: {Count ?? 0}.",
            ActivityKind.ReportSaved => "A problem report was saved.",
            ActivityKind.ReportFailed => "A problem report could not be saved.",
            _ => throw new ArgumentOutOfRangeException(nameof(Kind), Kind, null)
        };
    }
}

/// <summary>
/// The newest activity of the running app. It exists only in memory and is gone when the app ends.
/// Use it from the UI thread only.
/// </summary>
public sealed class ActivityLog
{
    public const int DefaultCapacity = 500;
    private readonly Queue<ActivityEntry> _entries = new();
    private readonly int _capacity;
    private long _lastId;

    // Ids start at the clock time. After a restart they are higher than all earlier ones, so a reader
    // that asks for "everything after the last id I saw" also gets the entries of the new run.
    public ActivityLog(int capacity = DefaultCapacity, DateTimeOffset? startTime = null)
    {
        _capacity = capacity;
        _lastId = (startTime ?? DateTimeOffset.UtcNow).ToUnixTimeMilliseconds();
    }

    public void Add(ActivityKind kind, string? app = null, int? count = null, SettingsAreas? settings = null)
    {
        string? fileName = string.IsNullOrEmpty(app) ? null : app[(app.LastIndexOfAny(['\\', '/']) + 1)..];
        _entries.Enqueue(new ActivityEntry(++_lastId, DateTimeOffset.UtcNow, kind, fileName, count, settings));
        if (_entries.Count > _capacity) { _ = _entries.Dequeue(); }
    }

    public IReadOnlyList<ActivityEntry> ReadAfter(long id) => [.. _entries.Where(e => e.Id > id)];
}
