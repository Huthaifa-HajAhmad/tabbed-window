using System.Runtime.InteropServices;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;

namespace TabbedWindow.Agent;

/// <summary>
/// Owns the system tray, global hotkeys, versioned settings store, workspace store,
/// named-pipe IPC server, command palette, and lightweight inline rename/save prompts.
/// </summary>
internal sealed class AgentRuntimeController : IDisposable
{
    private readonly AgentHost _host;
    private readonly SettingsStore _settingsStore;
    private readonly WorkspaceRestoreCoordinator _workspaces;
    private readonly PickerCoordinator _pickers;
    private readonly InlineTextPromptWindow _prompt = new();
    private readonly ActivityRecorder _activity;
    private readonly LastAppWindow _lastApp = new();
    private readonly SystemTrayHost _tray;
    private readonly GlobalHotkeyManager? _hotkeys;
    private readonly AgentIpcHandler _ipcHandler;
    private readonly AgentIpcServer? _ipcServer;
    private readonly Action _requestExit;
    private readonly bool _hotkeysEnabled;
    private AppSettings _settings;
    private List<string> _settingsWarnings = [];
    private bool _disposed;

    public AppSettings Settings => _settings;
    public string? PipeName => _ipcServer?.PipeName;
    public int HandledIpcCount => _ipcHandler.HandledCount;
    public string WorkspacesPath => _workspaces.Store.FilePath;

    public AgentRuntimeController(
        AgentHost host, SettingsStore settingsStore, AppSettings initialSettings,
        IReadOnlyList<string> initialWarnings, bool enableTray, bool enableHotkeys, Action requestExit,
        bool enableIpc = true, string? pipeName = null, string? workspacesPath = null)
    {
        _pickers = new PickerCoordinator(host);
        _host = host; _settingsStore = settingsStore; _settings = initialSettings;
        _settingsWarnings = [.. initialWarnings]; _hotkeysEnabled = enableHotkeys; _requestExit = requestExit;
        _activity = new ActivityRecorder(host);
        _workspaces = new WorkspaceRestoreCoordinator(
            new WorkspaceStore(workspacesPath), (uint)Environment.ProcessId, () => _host.State,
            () => _settings.ExcludedProcesses, _host.IsOnCurrentDesktop, (a, b, act) => _host.AttachPair(a, b, act),
            evt => ApplyWorkspaceEvent(evt));

        _host.GroupActionRequested += OnGroupAction;
        _host.RenameTabRequested += PromptRenameTab;
        _host.AutoGroupRuleDisableRequested += DisableAutoGroupRule;
        _host.StateChanged += SyncTrayAndHotkeys;

        _tray = new SystemTrayHost(enableTray, BuildSnapshot, OnTrayCommand, id => _hotkeys?.HandleWmHotkey(id) ?? false, () => _ipcHandler?.DrainOnUiThread(),
            (snapshot, x, y) => TrayMenu.Show(snapshot, _host.CurrentVisualOptions, _lastApp.Hwnd, _host.CanReopenGroup, x, y));
        _hotkeys = new GlobalHotkeyManager(_tray.Hwnd, OnHotkeyTriggered);
        _ipcHandler = new AgentIpcHandler(
            _tray.PostIpcWake, _host, _settingsStore, _workspaces,
            () => AgentHostV1Bridge.BuildStatusSnapshot(_host, _settings, AllWarnings()),
            ApplyLiveSettings, ReloadSettings, DisableAutoGroupRule,
            ExportDiagnostics,
            readActivity: _activity.ReadAfter);
        if (enableIpc) { _ipcServer = new AgentIpcServer(pipeName ?? AgentIpcProtocol.GetDefaultPipeName(), _ipcHandler.HandleAsync); }
        if (_hotkeysEnabled) { _hotkeys.ApplyConfig(_settings.Hotkeys); }
        _activity.AddShortcutsInUse(_hotkeys.Conflicts.Count);
        ApplyPopupLook();
        SyncTrayAndHotkeys();
    }

    public bool PreTranslateKey(uint message, nuint wParam) =>
        _prompt.PreTranslateKey(message, wParam) || _pickers.PreTranslateKey(message, wParam);

    public void Tick()
    {
        _ipcHandler.DrainOnUiThread();
        _workspaces.Tick();
        AgentReleaseBridge.MaybeRunDailyUpdateCheck(_settings);
        if (AgentReleaseBridge.ConsumePendingUpdateNotice() is { } notice)
        {
            _settingsWarnings = [.. _settingsWarnings.Where(w => !w.StartsWith("Update ", StringComparison.Ordinal)), notice];
            SyncTrayAndHotkeys();
        }
    }

    public void ReloadSettings()
    {
        SettingsLoadResult loaded = _settingsStore.LoadOrDefault();
        if (loaded.UsedFallbackForMalformedFile) { _activity.Add(ActivityKind.SettingsFileInvalid); _settingsWarnings = [.. loaded.Warnings]; SyncTrayAndHotkeys(); return; }
        _settingsWarnings = [.. loaded.Warnings];
        ApplyLiveSettings(loaded.Settings);
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _host.GroupActionRequested -= OnGroupAction; _host.RenameTabRequested -= PromptRenameTab;
        _host.AutoGroupRuleDisableRequested -= DisableAutoGroupRule; _host.StateChanged -= SyncTrayAndHotkeys;
        _ipcServer?.Dispose(); _prompt.Dispose(); _pickers.Dispose(); _activity.Dispose(); _hotkeys?.Dispose(); _tray.Dispose();
    }

    /// <summary>Opens the first-run page, which shows how to group two windows.</summary>
    public void ShowWelcome()
    {
        _settingsStore.EnsureFileExists(_settings);
        _ = AgentHostV1Bridge.TryLaunchSettings(PipeName, _settingsStore.FilePath, WorkspacesPath, "welcome");
    }

    /// <summary>The app has no window of its own, so this is the only sign that it started.</summary>
    public void ShowStartMessage() => _tray.ShowMessage(
        "Tabbed Window is running",
        $"{_settings.GroupingModifier.DescribeDrag()} a window onto the top edge of another one to group them. More options are in the icon next to the clock.");

    private void ApplyLiveSettings(AppSettings settings)
    {
        SettingsAreas changed = SettingsChanges.Find(_settings, settings);
        _settings = settings;
        _host.ApplySettings(settings);
        ApplyPopupLook();
        if (_hotkeysEnabled) { _hotkeys?.ApplyConfig(_settings.Hotkeys); }
        _activity.AddSettingsChanged(changed, _hotkeys?.Conflicts.Count ?? 0);
        SyncTrayAndHotkeys();
    }

    private void ApplyPopupLook()
    {
        _pickers.ApplyVisualOptions(_host.CurrentVisualOptions);
        _prompt.ApplyVisualOptions(_host.CurrentVisualOptions);
    }

    private void DisableAutoGroupRule(Guid ruleId)
    {
        IReadOnlyList<AutoGroupingRule> rules = _settings.AutoGroupingRules ?? [];
        List<AutoGroupingRule> next = [.. rules.Select(r => r.Id == ruleId ? r with { Enabled = false } : r)];
        AppSettings updated = _settings with { AutoGroupingRules = next };
        _settingsStore.SaveAtomic(updated);
        ApplyLiveSettings(updated);
    }

    private void OnTrayCommand(TrayCommand command)
    {
        switch (command)
        {
            case TrayCommand.CommandPalette: ShowCommandPalette(); break;
            case TrayCommand.GroupWith: _pickers.ShowGroupWith(_lastApp.Hwnd); break;
            case TrayCommand.SaveWorkspace:
                if (_host.State.FindLastUsedGroup() is { } toSave) { PromptSaveWorkspace(toSave); }
                break;
            case TrayCommand.TogglePause: _host.SetPaused(!_host.IsPaused); SyncTrayAndHotkeys(); break;
            case TrayCommand.UngroupAll: _host.UngroupAll(); break;
            case TrayCommand.ReopenGroup: _host.ReopenLastGroup(); break;
            case TrayCommand.OpenSettings: OpenSettingsApp(); break;
            case TrayCommand.OpenActivityLog: OpenSettingsApp("log"); break;
            case TrayCommand.OpenSettingsJson: OpenSettingsFile(); break;
            case TrayCommand.ReloadSettings: ReloadSettings(); break;
            case TrayCommand.ExportDiagnostics: ExportDiagnosticsFromUi(); break;
            case TrayCommand.Exit: _requestExit(); break;
        }
    }

    private void OnGroupAction(Guid groupId, GroupAction action, PixelRect anchor)
    {
        if (_host.State.FindGroupById(groupId) is not { } group) { return; }
        switch (action)
        {
            case GroupAction.ShowAllTabs: _pickers.ShowTabList(groupId, anchor); break;
            case GroupAction.AddWindow: _pickers.ShowAddWindow(groupId, anchor); break;
            case GroupAction.SaveWorkspace: PromptSaveWorkspace(group); break;
            case GroupAction.OpenAppearance: OpenSettingsApp("appearance"); break;
            case GroupAction.Ungroup: _host.UngroupGroup(groupId); break;
        }
    }

    private void OnHotkeyTriggered(HotkeyAction action)
    {
        TabGroup? activeGroup = FindActiveForegroundGroup();
        switch (action)
        {
            case HotkeyAction.CommandPalette: ShowCommandPalette(); break;
            case HotkeyAction.GroupWith: ShowGroupWithForForeground(); break;
            case HotkeyAction.ReopenGroup: _host.ReopenLastGroup(); break;
            case HotkeyAction.NextTab when activeGroup is not null: CycleTab(activeGroup, +1); break;
            case HotkeyAction.PreviousTab when activeGroup is not null: CycleTab(activeGroup, -1); break;
            case HotkeyAction.MoveTabLeft when activeGroup is not null: ShiftActiveTab(activeGroup, -1); break;
            case HotkeyAction.MoveTabRight when activeGroup is not null: ShiftActiveTab(activeGroup, +1); break;
            case HotkeyAction.ShowOverflow when activeGroup is not null && _host.Strips.TryGetValue(activeGroup.Id, out ITabStrip? s):
                _pickers.ShowTabList(activeGroup.Id, s.GetOverflowButtonScreenRect() is { IsEmpty: false } b ? b : activeGroup.ActiveMember.Bounds);
                break;
            case HotkeyAction.DetachTab when activeGroup is not null: _host.DetachTab(activeGroup.Id, activeGroup.ActiveWindow); break;
            case HotkeyAction.UngroupGroup when activeGroup is not null: _host.UngroupGroup(activeGroup.Id); break;
        }
    }

    private void ShowGroupWithForForeground() => _pickers.ShowGroupWith(WindowInspector.GetForegroundHwnd());

    private void ShowCommandPalette() => _pickers.ShowPalette(
        FindActiveForegroundGroup(), _settings.Hotkeys, _workspaces.Store.LoadOrDefault().Document,
        new PaletteActions(ShowGroupWithForForeground, (group, id) => PromptRenameTab(group.Id, id), PromptSaveWorkspace, OpenSettingsApp, ReloadSettings, ExportDiagnosticsFromUi));

    private void PromptRenameTab(Guid groupId, WindowIdentity id)
    {
        TabGroup? group = _host.State.FindGroupById(groupId);
        TabMember? member = group?.FindMember(id);
        if (group is null || member is null) { return; }
        nint prevFg = WindowInspector.GetForegroundHwnd();
        WindowIdentity? prevId = WindowInspector.TryGetIdentity(prevFg);
        int stripH = StripGeometry.StripHeightPixels(member.Dpi, _host.State.StripHeightDips);
        _prompt.Show(group.ActiveMember.Bounds with { Bottom = group.ActiveMember.Bounds.Top + stripH }, member.Dpi,
            "New name for this tab (empty = original name)", member.CustomTitle ?? member.Title, prevFg,
            h => prevId is { } pid && WindowInspector.TryGetIdentity(h) == pid,
            text => _host.SetTabCustomTitle(groupId, id, text));
    }

    private void PromptSaveWorkspace(TabGroup group)
    {
        Guid groupId = group.Id;
        nint prevFg = WindowInspector.GetForegroundHwnd();
        WindowIdentity? prevId = WindowInspector.TryGetIdentity(prevFg);
        uint dpi = group.ActiveMember.Dpi;
        int stripH = StripGeometry.StripHeightPixels(dpi, _host.State.StripHeightDips);
        _prompt.Show(group.ActiveMember.Bounds with { Bottom = group.ActiveMember.Bounds.Top + stripH }, dpi,
            "Name for this workspace", group.ActiveMember.DisplayTitle, prevFg,
            h => prevId is { } pid && WindowInspector.TryGetIdentity(h) == pid,
            name => SaveWorkspaceFromPrompt(groupId, name));
    }

    private void SaveWorkspaceFromPrompt(Guid groupId, string name)
    {
        if (string.IsNullOrWhiteSpace(name) || _host.State.FindGroupById(groupId) is not { } current) { return; }
        try
        {
            _ = _workspaces.SaveGroupAsWorkspace(name, current);
            if (_host.Strips.TryGetValue(groupId, out ITabStrip? strip)) { strip.ShowNotice($"Saved workspace \"{name.Trim()}\"", 2000); }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            if (_host.Strips.TryGetValue(groupId, out ITabStrip? strip)) { strip.ShowNotice($"Save failed: {ex.Message}", 2600); }
        }
    }

    private void ApplyWorkspaceEvent(WindowEvent evt)
    {
        switch (evt)
        {
            case SetTabPinnedRequested p: _host.SetTabPinned(p.GroupId, p.Window, p.IsPinned); break;
            case SetTabCustomTitleRequested c: _host.SetTabCustomTitle(c.GroupId, c.Window, c.CustomTitle); break;
            case SetTabAccentColorRequested a: _host.SetTabAccentColor(a.GroupId, a.Window, a.AccentColorHex); break;
            case SwitchTabRequested s: _host.RequestSwitch(s.GroupId, s.Target); break;
            case ToggleGroupMaximizeRequested m: _host.ToggleGroupMaximize(m.GroupId, m.WorkArea, m.Dpi); break;
        }
    }

    private void OpenSettingsApp(string? page = null)
    {
        _settingsStore.EnsureFileExists(_settings);
        if (!AgentHostV1Bridge.TryLaunchSettings(PipeName, _settingsStore.FilePath, WorkspacesPath, page)) { OpenSettingsFile(); }
    }

    private string ExportDiagnostics(bool includeWindowTitles)
    {
        try
        {
            string zip = AgentReleaseBridge.ExportDiagnostics(_host, _settings, AllWarnings(), new DiagnosticsExportOptions(includeWindowTitles));
            _activity.Add(ActivityKind.ReportSaved);
            return zip;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _activity.Add(ActivityKind.ReportFailed); throw; }
    }

    private void ExportDiagnosticsFromUi()
    {
        try
        {
            string zip = ExportDiagnostics(includeWindowTitles: false);
            if (_host.State.FindLastUsedGroup() is { } group && _host.Strips.TryGetValue(group.Id, out ITabStrip? s)) { s.ShowNotice("Problem report saved", 2200); }
            string? dir = Path.GetDirectoryName(zip);
            if (!string.IsNullOrEmpty(dir)) { _ = ShellExecuteW(0, "open", dir, null, null, 1); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _settingsWarnings = [.. _settingsWarnings, $"Problem report could not be saved: {ex.Message}"]; SyncTrayAndHotkeys(); }
    }

    private void OpenSettingsFile() { _settingsStore.EnsureFileExists(_settings); _ = ShellExecuteW(0, "open", _settingsStore.FilePath, null, null, 1); }
    private TabGroup? FindActiveForegroundGroup() => WindowInspector.TryGetIdentity(WindowInspector.GetForegroundHwnd()) is { } win ? _host.State.FindGroupByWindow(win) : null;
    private void CycleTab(TabGroup g, int delta) { int i = Math.Max(0, g.Members.ToList().FindIndex(m => m.Identity == g.ActiveWindow)); _host.RequestSwitch(g.Id, g.Members[(i + delta + g.Members.Count) % g.Members.Count].Identity); }
    private void ShiftActiveTab(TabGroup g, int delta) { int i = Math.Max(0, g.Members.ToList().FindIndex(m => m.Identity == g.ActiveWindow)); int t = Math.Clamp(i + delta, 0, g.Members.Count - 1); if (t != i) { _host.ReorderTab(g.Id, g.ActiveWindow, t); } }
    private void SyncTrayAndHotkeys() { _lastApp.Observe(WindowInspector.GetForegroundHwnd(), _settings.ExcludedProcesses); if (_hotkeysEnabled) { _hotkeys?.SetState(FindActiveForegroundGroup() is not null, _host.IsPaused); } _tray.RefreshStatus(); }
    private List<string> AllWarnings() => [.. _settingsWarnings, .. (_hotkeys?.Conflicts ?? [])];
    private TrayMenuSnapshot BuildSnapshot() => new(_host.State.Groups.Count, _host.IsPaused, AllWarnings());

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint ShellExecuteW(nint hwnd, string? op, string file, string? param, string? dir, int show);
}
