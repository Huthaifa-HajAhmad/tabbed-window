using System.Globalization;
using System.Runtime.InteropServices;
using WindowsTabber.Core;
using WindowsTabber.Platform;
using WindowsTabber.Strip;

namespace WindowsTabber.Agent;

/// <summary>
/// Owns the system tray, global hotkeys, versioned settings store, and shared searchable picker
/// for Overflow and "Group with..." flows. Disposes cleanly and restores shortcuts on exit.
/// </summary>
internal sealed class AgentRuntimeController : IDisposable
{
    private readonly AgentHost _host;
    private readonly SettingsStore _settingsStore;
    private readonly SearchablePickerWindow _picker = new();
    private readonly SystemTrayHost _tray;
    private readonly GlobalHotkeyManager? _hotkeys;
    private readonly Action _requestExit;
    private readonly bool _hotkeysEnabled;
    private AppSettings _settings;
    private List<string> _settingsWarnings = [];
    private bool _disposed;

    public AppSettings Settings => _settings;

    public AgentRuntimeController(
        AgentHost host,
        SettingsStore settingsStore,
        AppSettings initialSettings,
        IReadOnlyList<string> initialWarnings,
        bool enableTray,
        bool enableHotkeys,
        Action requestExit)
    {
        _host = host;
        _settingsStore = settingsStore;
        _settings = initialSettings;
        _settingsWarnings = [.. initialWarnings];
        _hotkeysEnabled = enableHotkeys;
        _requestExit = requestExit;

        _host.OverflowRequested += ShowOverflowPicker;
        _host.StateChanged += SyncTrayAndHotkeys;

        _tray = new SystemTrayHost(enableTray, BuildSnapshot, OnTrayCommand, id => _hotkeys?.HandleWmHotkey(id) ?? false);
        _hotkeys = new GlobalHotkeyManager(_tray.Hwnd, OnHotkeyTriggered);
        if (_hotkeysEnabled) { _hotkeys?.ApplyConfig(_settings.Hotkeys); }
        SyncTrayAndHotkeys();
    }

    public bool PreTranslateKey(uint message, nuint wParam) =>
        _picker.PreTranslateKey(message, wParam);

    public void ReloadSettings()
    {
        SettingsLoadResult loaded = _settingsStore.LoadOrDefault();
        if (loaded.UsedFallbackForMalformedFile)
        {
            // Keep the last valid runtime settings active when a live edit contains malformed JSON.
            _settingsWarnings = [.. loaded.Warnings];
            SyncTrayAndHotkeys();
            return;
        }

        _settings = loaded.Settings;
        _settingsWarnings = [.. loaded.Warnings];
        _host.ApplySettings(_settings);
        if (_hotkeysEnabled) { _hotkeys?.ApplyConfig(_settings.Hotkeys); }
        SyncTrayAndHotkeys();
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _host.OverflowRequested -= ShowOverflowPicker;
        _host.StateChanged -= SyncTrayAndHotkeys;
        _picker.Dispose();
        _hotkeys?.Dispose();
        _tray.Dispose();
    }

    private void OnTrayCommand(TrayCommand command)
    {
        switch (command)
        {
            case TrayCommand.GroupWith: ShowGroupWithPicker(); break;
            case TrayCommand.TogglePause:
                _host.SetPaused(!_host.IsPaused);
                SyncTrayAndHotkeys();
                break;
            case TrayCommand.UngroupAll: _host.UngroupAll(); break;
            case TrayCommand.OpenSettings: OpenSettingsFile(); break;
            case TrayCommand.ReloadSettings: ReloadSettings(); break;
            case TrayCommand.Exit: _requestExit(); break;
        }
    }

    private void OnHotkeyTriggered(HotkeyAction action)
    {
        TabGroup? activeGroup = FindActiveForegroundGroup();
        switch (action)
        {
            case HotkeyAction.GroupWith: ShowGroupWithPicker(); break;
            case HotkeyAction.NextTab when activeGroup is not null: CycleTab(activeGroup, +1); break;
            case HotkeyAction.PreviousTab when activeGroup is not null: CycleTab(activeGroup, -1); break;
            case HotkeyAction.MoveTabLeft when activeGroup is not null: ShiftActiveTab(activeGroup, -1); break;
            case HotkeyAction.MoveTabRight when activeGroup is not null: ShiftActiveTab(activeGroup, +1); break;
            case HotkeyAction.ShowOverflow when activeGroup is not null && _host.Strips.TryGetValue(activeGroup.Id, out ITabStrip? strip):
                PixelRect btn = strip.GetOverflowButtonScreenRect();
                PixelRect anchor = btn.IsEmpty ? activeGroup.ActiveMember.Bounds : btn;
                ShowOverflowPicker(activeGroup.Id, anchor);
                break;
            case HotkeyAction.DetachTab when activeGroup is not null:
                _host.DetachTab(activeGroup.Id, activeGroup.ActiveWindow);
                break;
            case HotkeyAction.UngroupGroup when activeGroup is not null:
                _host.UngroupGroup(activeGroup.Id);
                break;
        }
    }

    private void ShowOverflowPicker(Guid groupId, PixelRect anchorRect)
    {
        TabGroup? group = _host.State.FindGroupById(groupId);
        if (group is null) { return; }
        nint prevFg = WindowInspector.GetForegroundHwnd();
        WindowIdentity? prevId = WindowInspector.TryGetIdentity(prevFg);
        List<PickerItem> items = new(group.Members.Count);
        Dictionary<string, WindowIdentity> identityMap = [];
        for (int i = 0; i < group.Members.Count; i++)
        {
            TabMember m = group.Members[i];
            string key = m.Identity.Hwnd.ToString(CultureInfo.InvariantCulture);
            identityMap[key] = m.Identity;
            string title = string.IsNullOrWhiteSpace(m.Title) ? "Window" : m.Title;
            string sub = m.IsUnresponsive ? "Not responding" : (m.Identity == group.ActiveWindow ? "Active tab" : "Tab");
            items.Add(new PickerItem(key, title, sub, m.Identity == group.ActiveWindow));
        }

        _picker.Show(
            anchorRect,
            group.ActiveMember.Dpi,
            "Filter tabs…",
            items,
            prevFg,
            h => prevId is { } id && WindowInspector.TryGetIdentity(h) == id,
            chosen =>
            {
                TabGroup? currentGroup = _host.State.FindGroupById(groupId);
                if (currentGroup is null || !identityMap.TryGetValue(chosen.Id, out WindowIdentity targetId)) { return false; }
                if (currentGroup.FindMember(targetId) is null || WindowInspector.TryGetIdentity(targetId.Hwnd) != targetId) { return false; }
                _host.RequestSwitch(groupId, targetId);
                return true;
            });
    }

    private void ShowGroupWithPicker()
    {
        if (_host.IsPaused) { return; }
        nint activeHwnd = WindowInspector.GetForegroundHwnd();
        WindowIdentity? activeId = WindowInspector.TryGetIdentity(activeHwnd);
        if (activeId is null || !WindowEligibilityInspector.EvaluateEligibility(activeHwnd, (uint)Environment.ProcessId, _settings.ExcludedProcesses).IsEligible)
        {
            return;
        }

        PixelRect activeBounds = WindowInspector.TryGetExtendedFrameBounds(activeHwnd) ?? new PixelRect(200, 200, 800, 600);
        uint dpi = WindowInspector.GetWindowDpi(activeHwnd);
        List<GroupableWindowInfo> candidates = _host.GetGroupableCandidates(activeHwnd);
        Dictionary<string, WindowIdentity> identityMap = [];
        List<PickerItem> items = new(candidates.Count);
        foreach (GroupableWindowInfo c in candidates)
        {
            string key = c.Identity.Hwnd.ToString(CultureInfo.InvariantCulture);
            identityMap[key] = c.Identity;
            items.Add(new PickerItem(
                key,
                string.IsNullOrWhiteSpace(c.Title) ? c.ProcessName : c.Title,
                _host.State.FindGroupByWindow(c.Identity) is not null ? $"Group · {c.ProcessName}" : c.ProcessName));
        }
        if (items.Count == 0) { return; }

        int anchorX = activeBounds.Left + ((activeBounds.Width + DpiScale.DipToPixels(360, dpi)) / 2);
        PixelRect anchor = new(anchorX - 10, activeBounds.Top + 10, anchorX, activeBounds.Top + 40);
        _picker.Show(
            anchor, dpi, "Group active window with…", items, activeHwnd,
            h => WindowInspector.TryGetIdentity(h) == activeId.Value,
            chosen =>
            {
                if (!identityMap.TryGetValue(chosen.Id, out WindowIdentity targetId)) { return false; }
                if (WindowInspector.TryGetIdentity(targetId.Hwnd) != targetId || WindowInspector.TryGetIdentity(activeId.Value.Hwnd) != activeId.Value) { return false; }
                _host.AttachPair(targetId.Hwnd, activeId.Value.Hwnd, activateIncoming: true);
                return true;
            });
    }

    private void OpenSettingsFile()
    {
        _settingsStore.EnsureFileExists(_settings);
        _ = ShellExecuteW(0, "open", _settingsStore.FilePath, null, null, 1);
    }

    private TabGroup? FindActiveForegroundGroup()
    {
        nint fg = WindowInspector.GetForegroundHwnd();
        WindowIdentity? id = WindowInspector.TryGetIdentity(fg);
        return id is { } win ? _host.State.FindGroupByWindow(win) : null;
    }

    private void CycleTab(TabGroup group, int delta)
    {
        int idx = 0;
        for (int i = 0; i < group.Members.Count; i++)
        {
            if (group.Members[i].Identity == group.ActiveWindow) { idx = i; break; }
        }

        int next = (idx + delta + group.Members.Count) % group.Members.Count;
        _host.RequestSwitch(group.Id, group.Members[next].Identity);
    }

    private void ShiftActiveTab(TabGroup group, int delta)
    {
        int idx = 0;
        for (int i = 0; i < group.Members.Count; i++)
        {
            if (group.Members[i].Identity == group.ActiveWindow) { idx = i; break; }
        }

        int target = Math.Clamp(idx + delta, 0, group.Members.Count - 1);
        if (target != idx) { _host.ReorderTab(group.Id, group.ActiveWindow, target); }
    }

    private void SyncTrayAndHotkeys()
    {
        bool hasActiveGroup = FindActiveForegroundGroup() is not null;
        if (_hotkeysEnabled) { _hotkeys?.SetState(hasActiveGroup, _host.IsPaused); }
        _tray.RefreshStatus();
    }

    private TrayMenuSnapshot BuildSnapshot()
    {
        List<string> warnings = [.. _settingsWarnings, .. (_hotkeys?.Conflicts ?? [])];
        return new TrayMenuSnapshot(_host.State.Groups.Count, _host.IsPaused, warnings);
    }

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint ShellExecuteW(nint hwnd, string? op, string file, string? param, string? dir, int show);
}
