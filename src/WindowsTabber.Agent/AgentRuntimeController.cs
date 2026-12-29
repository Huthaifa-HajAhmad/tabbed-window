using System.Globalization;
using System.Runtime.InteropServices;
using WindowsTabber.Core;
using WindowsTabber.Platform;
using WindowsTabber.Strip;

namespace WindowsTabber.Agent;

/// <summary>
/// Owns the system tray, global hotkeys, versioned settings store, workspace store,
/// named-pipe IPC server, command palette, and lightweight inline rename/save prompts.
/// </summary>
internal sealed class AgentRuntimeController : IDisposable
{
    private readonly AgentHost _host;
    private readonly SettingsStore _settingsStore;
    private readonly WorkspaceRestoreCoordinator _workspaces;
    private readonly SearchablePickerWindow _picker = new();
    private readonly InlineTextPromptWindow _prompt = new();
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
        _host = host; _settingsStore = settingsStore; _settings = initialSettings;
        _settingsWarnings = [.. initialWarnings]; _hotkeysEnabled = enableHotkeys; _requestExit = requestExit;
        _workspaces = new WorkspaceRestoreCoordinator(
            new WorkspaceStore(workspacesPath), (uint)Environment.ProcessId, () => _host.State,
            () => _settings.ExcludedProcesses, _host.IsOnCurrentDesktop, (a, b, act) => _host.AttachPair(a, b, act),
            evt => ApplyWorkspaceEvent(evt));

        _host.OverflowRequested += ShowOverflowPicker;
        _host.RenameTabRequested += PromptRenameTab;
        _host.AutoGroupRuleDisableRequested += DisableAutoGroupRule;
        _host.StateChanged += SyncTrayAndHotkeys;

        _tray = new SystemTrayHost(enableTray, BuildSnapshot, OnTrayCommand, id => _hotkeys?.HandleWmHotkey(id) ?? false, () => _ipcHandler?.DrainOnUiThread());
        _hotkeys = new GlobalHotkeyManager(_tray.Hwnd, OnHotkeyTriggered);
        _ipcHandler = new AgentIpcHandler(
            _tray.PostIpcWake, _host, _settingsStore, _workspaces,
            () => AgentHostV1Bridge.BuildStatusSnapshot(_host, _settings, AllWarnings()),
            ApplyLiveSettings, ReloadSettings, DisableAutoGroupRule,
            includeTitles => AgentReleaseBridge.ExportDiagnostics(_host, _settings, AllWarnings(), new DiagnosticsExportOptions(includeTitles)));
        if (enableIpc) { _ipcServer = new AgentIpcServer(pipeName ?? AgentIpcProtocol.GetDefaultPipeName(), _ipcHandler.HandleAsync); }
        if (_hotkeysEnabled) { _hotkeys.ApplyConfig(_settings.Hotkeys); }
        SyncTrayAndHotkeys();
    }

    public bool PreTranslateKey(uint message, nuint wParam) =>
        _prompt.PreTranslateKey(message, wParam) || _picker.PreTranslateKey(message, wParam);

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
        if (loaded.UsedFallbackForMalformedFile) { _settingsWarnings = [.. loaded.Warnings]; SyncTrayAndHotkeys(); return; }
        _settingsWarnings = [.. loaded.Warnings];
        ApplyLiveSettings(loaded.Settings);
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _host.OverflowRequested -= ShowOverflowPicker; _host.RenameTabRequested -= PromptRenameTab;
        _host.AutoGroupRuleDisableRequested -= DisableAutoGroupRule; _host.StateChanged -= SyncTrayAndHotkeys;
        _ipcServer?.Dispose(); _prompt.Dispose(); _picker.Dispose(); _hotkeys?.Dispose(); _tray.Dispose();
    }

    private void ApplyLiveSettings(AppSettings settings)
    {
        _settings = settings;
        _host.ApplySettings(settings);
        if (_hotkeysEnabled) { _hotkeys?.ApplyConfig(_settings.Hotkeys); }
        SyncTrayAndHotkeys();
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
            case TrayCommand.GroupWith: ShowGroupWithPicker(); break;
            case TrayCommand.SaveWorkspace:
                TabGroup? toSave = FindActiveForegroundGroup() ?? (_host.State.Groups.Count > 0 ? _host.State.Groups[0] : null);
                if (toSave is not null) { PromptSaveWorkspace(toSave); }
                break;
            case TrayCommand.TogglePause: _host.SetPaused(!_host.IsPaused); SyncTrayAndHotkeys(); break;
            case TrayCommand.UngroupAll: _host.UngroupAll(); break;
            case TrayCommand.OpenSettings: OpenSettingsApp(); break;
            case TrayCommand.OpenSettingsJson: OpenSettingsFile(); break;
            case TrayCommand.ReloadSettings: ReloadSettings(); break;
            case TrayCommand.ExportDiagnostics: ExportDiagnosticsFromUi(); break;
            case TrayCommand.Exit: _requestExit(); break;
        }
    }

    private void OnHotkeyTriggered(HotkeyAction action)
    {
        TabGroup? activeGroup = FindActiveForegroundGroup();
        switch (action)
        {
            case HotkeyAction.CommandPalette: ShowCommandPalette(); break;
            case HotkeyAction.GroupWith: ShowGroupWithPicker(); break;
            case HotkeyAction.NextTab when activeGroup is not null: CycleTab(activeGroup, +1); break;
            case HotkeyAction.PreviousTab when activeGroup is not null: CycleTab(activeGroup, -1); break;
            case HotkeyAction.MoveTabLeft when activeGroup is not null: ShiftActiveTab(activeGroup, -1); break;
            case HotkeyAction.MoveTabRight when activeGroup is not null: ShiftActiveTab(activeGroup, +1); break;
            case HotkeyAction.ShowOverflow when activeGroup is not null && _host.Strips.TryGetValue(activeGroup.Id, out ITabStrip? s):
                ShowOverflowPicker(activeGroup.Id, s.GetOverflowButtonScreenRect() is { IsEmpty: false } b ? b : activeGroup.ActiveMember.Bounds);
                break;
            case HotkeyAction.DetachTab when activeGroup is not null: _host.DetachTab(activeGroup.Id, activeGroup.ActiveWindow); break;
            case HotkeyAction.UngroupGroup when activeGroup is not null: _host.UngroupGroup(activeGroup.Id); break;
        }
    }

    private void ShowCommandPalette()
    {
        nint prevFg = WindowInspector.GetForegroundHwnd();
        WindowIdentity? prevId = WindowInspector.TryGetIdentity(prevFg);
        TabGroup? activeGroup = FindActiveForegroundGroup();
        PaletteMenuModel model = CommandPaletteBuilder.Build(
            _host, activeGroup, _workspaces.Store.LoadOrDefault().Document, ShowGroupWithPicker,
            (g, id) => PromptRenameTab(g.Id, id), PromptSaveWorkspace,
            _ => OpenSettingsApp("workspaces"), (gid, id, _) => _host.UndoAutoGroup(gid, id, disableRule: true),
            () => OpenSettingsApp(), ReloadSettings, ExportDiagnosticsFromUi);

        PixelRect anchor = activeGroup?.ActiveMember.Bounds ?? WindowInspector.TryGetExtendedFrameBounds(prevFg) ?? new PixelRect(260, 200, 900, 600);
        uint dpi = WindowInspector.GetWindowDpi(prevFg);
        PixelRect popAnchor = new(anchor.Left + ((anchor.Width + DpiScale.DipToPixels(360, dpi)) / 2) - 10, anchor.Top + 12, anchor.Left + ((anchor.Width + DpiScale.DipToPixels(360, dpi)) / 2), anchor.Top + 42);
        _picker.Show(popAnchor, dpi, "Type a tab, workspace, or command…", model.Items, prevFg,
            h => prevId is { } id && WindowInspector.TryGetIdentity(h) == id,
            chosen => { if (!model.Actions.TryGetValue(chosen.Id, out Action? act)) { return false; } act(); return true; });
    }

    private void PromptRenameTab(Guid groupId, WindowIdentity id)
    {
        TabGroup? group = _host.State.FindGroupById(groupId);
        TabMember? member = group?.FindMember(id);
        if (group is null || member is null) { return; }
        nint prevFg = WindowInspector.GetForegroundHwnd();
        WindowIdentity? prevId = WindowInspector.TryGetIdentity(prevFg);
        int stripH = StripGeometry.StripHeightPixels(member.Dpi, _host.State.StripHeightDips);
        _prompt.Show(group.ActiveMember.Bounds with { Bottom = group.ActiveMember.Bounds.Top + stripH }, member.Dpi,
            "Rename tab (leave blank to reset):", member.CustomTitle ?? member.Title, prevFg,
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
            "Save active group as workspace:", group.ActiveMember.DisplayTitle, prevFg,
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

    private void ShowOverflowPicker(Guid groupId, PixelRect anchorRect)
    {
        TabGroup? group = _host.State.FindGroupById(groupId);
        if (group is null) { return; }
        nint prevFg = WindowInspector.GetForegroundHwnd();
        WindowIdentity? prevId = WindowInspector.TryGetIdentity(prevFg);
        Dictionary<string, WindowIdentity> map = [];
        List<PickerItem> items = group.Members.Select(m => { string k = m.Identity.Hwnd.ToString(CultureInfo.InvariantCulture); map[k] = m.Identity; return new PickerItem(k, m.DisplayTitle, m.IsUnresponsive ? "Not responding" : (m.IsPinned ? "Pinned" : "Tab"), m.Identity == group.ActiveWindow); }).ToList();
        _picker.Show(anchorRect, group.ActiveMember.Dpi, "Filter tabs…", items, prevFg, h => prevId is { } id && WindowInspector.TryGetIdentity(h) == id,
            chosen => { if (_host.State.FindGroupById(groupId) is not { } g || !map.TryGetValue(chosen.Id, out WindowIdentity t) || g.FindMember(t) is null || WindowInspector.TryGetIdentity(t.Hwnd) != t) { return false; } _host.RequestSwitch(groupId, t); return true; });
    }

    private void ShowGroupWithPicker()
    {
        if (_host.IsPaused) { return; }
        nint activeHwnd = WindowInspector.GetForegroundHwnd();
        if (WindowInspector.TryGetIdentity(activeHwnd) is not { } activeId || !_host.IsGroupEligible(activeHwnd)) { return; }
        PixelRect b = WindowInspector.TryGetExtendedFrameBounds(activeHwnd) ?? new PixelRect(200, 200, 800, 600);
        uint dpi = WindowInspector.GetWindowDpi(activeHwnd);
        Dictionary<string, WindowIdentity> map = [];
        List<PickerItem> items = _host.GetGroupableCandidates(activeHwnd).Select(c => { string k = c.Identity.Hwnd.ToString(CultureInfo.InvariantCulture); map[k] = c.Identity; return new PickerItem(k, string.IsNullOrWhiteSpace(c.Title) ? c.ProcessName : c.Title, c.ProcessName); }).ToList();
        if (items.Count == 0) { return; }
        int x = b.Left + ((b.Width + DpiScale.DipToPixels(360, dpi)) / 2);
        _picker.Show(new PixelRect(x - 10, b.Top + 10, x, b.Top + 40), dpi, "Group active window with…", items, activeHwnd, h => WindowInspector.TryGetIdentity(h) == activeId,
            chosen => { if (!map.TryGetValue(chosen.Id, out WindowIdentity t) || WindowInspector.TryGetIdentity(t.Hwnd) != t || WindowInspector.TryGetIdentity(activeId.Hwnd) != activeId) { return false; } _host.AttachPair(t.Hwnd, activeId.Hwnd, activateIncoming: true); return true; });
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

    private void ExportDiagnosticsFromUi()
    {
        try
        {
            string zip = AgentReleaseBridge.ExportDiagnostics(_host, _settings, AllWarnings(), new DiagnosticsExportOptions(IncludeWindowTitles: false));
            if (_host.State.Groups.Count > 0 && _host.Strips.TryGetValue(_host.State.Groups[0].Id, out ITabStrip? s)) { s.ShowNotice("Diagnostics bundle exported locally", 2200); }
            string? dir = Path.GetDirectoryName(zip);
            if (!string.IsNullOrEmpty(dir)) { _ = ShellExecuteW(0, "open", dir, null, null, 1); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _settingsWarnings = [.. _settingsWarnings, $"Diagnostics export failed: {ex.Message}"]; SyncTrayAndHotkeys(); }
    }

    private void OpenSettingsFile() { _settingsStore.EnsureFileExists(_settings); _ = ShellExecuteW(0, "open", _settingsStore.FilePath, null, null, 1); }
    private TabGroup? FindActiveForegroundGroup() => WindowInspector.TryGetIdentity(WindowInspector.GetForegroundHwnd()) is { } win ? _host.State.FindGroupByWindow(win) : null;
    private void CycleTab(TabGroup g, int delta) { int i = Math.Max(0, g.Members.ToList().FindIndex(m => m.Identity == g.ActiveWindow)); _host.RequestSwitch(g.Id, g.Members[(i + delta + g.Members.Count) % g.Members.Count].Identity); }
    private void ShiftActiveTab(TabGroup g, int delta) { int i = Math.Max(0, g.Members.ToList().FindIndex(m => m.Identity == g.ActiveWindow)); int t = Math.Clamp(i + delta, 0, g.Members.Count - 1); if (t != i) { _host.ReorderTab(g.Id, g.ActiveWindow, t); } }
    private void SyncTrayAndHotkeys() { if (_hotkeysEnabled) { _hotkeys?.SetState(FindActiveForegroundGroup() is not null, _host.IsPaused); } _tray.RefreshStatus(); }
    private List<string> AllWarnings() => [.. _settingsWarnings, .. (_hotkeys?.Conflicts ?? [])];
    private TrayMenuSnapshot BuildSnapshot() => new(_host.State.Groups.Count, _host.IsPaused, AllWarnings());

    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern nint ShellExecuteW(nint hwnd, string? op, string file, string? param, string? dir, int show);
}
