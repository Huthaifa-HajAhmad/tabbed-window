using System.ComponentModel;
using System.Diagnostics;
using TabbedWindow.Core;
using TabbedWindow.Platform;

namespace TabbedWindow.Settings;

/// <summary>
/// Connects the on-demand WinUI 3 Settings window to TabbedWindow.Agent over a same-user
/// named pipe, falling back cleanly to atomic local JSON writes when the agent is offline.
/// </summary>
public sealed class SettingsController
{
    private readonly SettingsStore _settingsStore;
    private readonly WorkspaceStore _workspaceStore;
    private readonly StartupRegistration _startup = new();
    private readonly CrashLogStore _crashLogs = new();
    private readonly AgentIpcClient _ipc;
    private readonly bool _hasExplicitPipe;
    private readonly EditQueue _queue = new(); // Without it, a slow old answer could replace a newer edit.

    public AppSettings CurrentSettings { get; private set; } = AppSettings.Default;
    public WorkspaceDocument Workspaces { get; private set; } = WorkspaceDocument.Empty;
    public AgentStatusSnapshot? AgentStatus { get; private set; }
    public bool IsConnected { get; private set; }
    public bool StartWithWindows { get; private set; }
    public static string AppVersion => AppVersionInfo.CurrentVersion;
    public string? LastCrashSummary { get; private set; }
    public UpdateCheckResult? LastUpdateCheck { get; private set; }
    public string? LastDiagnosticsZipPath { get; private set; }
    public IReadOnlyList<string> Warnings { get; private set; } = [];
    public string? LastError { get; private set; }
    public string SettingsFilePath => _settingsStore.FilePath;
    public string WorkspacesFilePath => _workspaceStore.FilePath;

    public event Action? StateChanged;

    public SettingsController(SettingsLaunchOptions options)
    {
        _settingsStore = new SettingsStore(options.SettingsPath);
        _workspaceStore = new WorkspaceStore(options.WorkspacesPath);
        _hasExplicitPipe = !string.IsNullOrWhiteSpace(options.PipeName);
        _ipc = new AgentIpcClient(options.PipeName ?? AgentIpcProtocol.GetDefaultPipeName());
    }

    public Task RefreshAsync()
    {
        int edit = _queue.LatestEdit;
        return _queue.RunAsync(() => RefreshNowAsync(edit));
    }

    /// <summary>
    /// Shows the new settings at once and saves them when it is their turn. Every edit contains all earlier ones,
    /// so an edit that is no longer the latest does not need to be sent.
    /// </summary>
    public Task ApplySettingsAsync(AppSettings updated)
    {
        SettingsValidationResult validated = AppSettingsValidator.Validate(updated);
        CurrentSettings = validated.Settings;
        Warnings = validated.Warnings;
        LastError = null;
        int edit = _queue.StartEdit();
        return _queue.RunAsync(() => edit == _queue.LatestEdit ? SaveAsync(validated.Settings, edit) : Task.CompletedTask);
    }

    /// <summary>Completes when no change is waiting to be saved.</summary>
    public Task FinishSavingAsync() => _queue.RunAsync(() => Task.CompletedTask);

    private void ShowSettings(AppSettings settings, int edit)
    {
        if (edit == _queue.LatestEdit) { CurrentSettings = settings; }
    }

    private async Task RefreshNowAsync(int edit)
    {
        SettingsLoadResult local = _settingsStore.LoadOrDefault();
        WorkspaceLoadResult wsLocal = _workspaceStore.LoadOrDefault();
        ShowSettings(local.Settings, edit);
        Workspaces = wsLocal.Document;
        Warnings = [.. local.Warnings, .. wsLocal.Warnings];
        StartWithWindows = _startup.IsEnabled();
        LastCrashSummary = _crashLogs.TryGetLatestSummary();
        LastError = null;

        IpcResponse statusReply = await _ipc.SendAsync(new IpcRequest(IpcActions.GetStatus), timeoutMs: 1200);
        if (statusReply.Ok && statusReply.Status is { } status)
        {
            IsConnected = true;
            AgentStatus = status;
            ShowSettings(status.EffectiveSettings, edit);
            StartWithWindows = status.StartWithWindows;
            Warnings = [.. status.Warnings, .. wsLocal.Warnings];
        }
        else
        {
            IsConnected = false;
            AgentStatus = null;
        }

        IpcResponse wsReply = IsConnected
            ? await _ipc.SendAsync(new IpcRequest(IpcActions.GetWorkspaces), timeoutMs: 1200)
            : new IpcResponse(false);
        if (wsReply.Ok && wsReply.Workspaces is { } doc)
        {
            Workspaces = doc;
        }

        StateChanged?.Invoke();
    }

    private async Task SaveAsync(AppSettings settings, int edit)
    {
        if (IsConnected || _hasExplicitPipe)
        {
            IpcResponse reply = await _ipc.SendAsync(new IpcRequest(IpcActions.ApplySettings, Settings: settings));
            if (reply.Ok && reply.Status is { } status)
            {
                IsConnected = true;
                AgentStatus = status;
                ShowSettings(status.EffectiveSettings, edit);
                Warnings = status.Warnings;
                StateChanged?.Invoke();
                return;
            }
        }

        try
        {
            _settingsStore.SaveAtomic(settings);
            IsConnected = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastError = $"Your changes could not be saved: {ex.Message}";
        }

        StateChanged?.Invoke();
    }

    public async Task TogglePauseAsync() => await SendSimpleActionAsync(IpcActions.TogglePause);
    public async Task ReloadAsync() => await SendSimpleActionAsync(IpcActions.ReloadSettings);
    public async Task UngroupAllAsync() => await SendSimpleActionAsync(IpcActions.UngroupAll);
    public async Task UngroupGroupAsync(Guid groupId) => await SendSimpleActionAsync(IpcActions.UngroupGroup, groupId);
    public async Task DisableRuleAsync(Guid ruleId) => await SendSimpleActionAsync(IpcActions.DisableAutoGroupRule, ruleId);

    public async Task SaveActiveWorkspaceAsync(string name, Guid? groupId = null)
    {
        if (string.IsNullOrWhiteSpace(name)) { LastError = "Enter a workspace name first."; StateChanged?.Invoke(); return; }
        IpcResponse reply = await _ipc.SendAsync(new IpcRequest(IpcActions.SaveActiveWorkspace, TargetId: groupId, Name: name.Trim()));
        if (reply.Ok && reply.Workspaces is { } doc) { Workspaces = doc; LastError = null; }
        else { LastError = reply.Error ?? "Start Tabbed Window and group some windows first."; }
        StateChanged?.Invoke();
    }

    public async Task<WorkspaceRestorePlan?> PreviewWorkspaceRestoreAsync(Guid workspaceId)
    {
        IpcResponse reply = await _ipc.SendAsync(new IpcRequest(IpcActions.PreviewWorkspaceRestore, TargetId: workspaceId));
        if (reply.Ok && reply.RestorePlan is { } plan) { LastError = null; return plan; }
        LastError = reply.Error ?? "Start Tabbed Window first, then open the workspace again.";
        StateChanged?.Invoke();
        return null;
    }

    public async Task RestoreWorkspaceAsync(Guid workspaceId, IReadOnlyList<int> launchIndices)
    {
        IpcResponse reply = await _ipc.SendAsync(new IpcRequest(IpcActions.RestoreWorkspace, TargetId: workspaceId, LaunchEntryIndices: launchIndices));
        if (reply.Ok && reply.Status is { } status) { AgentStatus = status; LastError = null; }
        else { LastError = reply.Error ?? "The workspace could not be opened."; }
        StateChanged?.Invoke();
    }

    public async Task DeleteWorkspaceAsync(Guid workspaceId)
    {
        if (IsConnected)
        {
            IpcResponse reply = await _ipc.SendAsync(new IpcRequest(IpcActions.DeleteWorkspace, TargetId: workspaceId));
            if (reply.Ok && reply.Workspaces is { } doc) { Workspaces = doc; StateChanged?.Invoke(); return; }
        }

        Workspaces = _workspaceStore.Delete(workspaceId);
        StateChanged?.Invoke();
    }

    public async Task SetStartupStateAsync(bool enabled)
    {
        if (IsConnected)
        {
            IpcResponse reply = await _ipc.SendAsync(new IpcRequest(IpcActions.SetStartupState, Flag: enabled));
            if (reply.Ok && reply.StartupEnabled is { } actual) { StartWithWindows = actual; LastError = null; StateChanged?.Invoke(); return; }
        }
        try
        {
            string agentExe = Path.Combine(AppContext.BaseDirectory, "TabbedWindow.Agent.exe");
            if (enabled && !File.Exists(agentExe))
            {
                StartWithWindows = _startup.IsEnabled();
                LastError = "The app file TabbedWindow.Agent.exe was not found next to Settings. Start Tabbed Window first, or use the installed copy.";
                StateChanged?.Invoke();
                return;
            }

            _startup.SetEnabled(enabled, enabled ? agentExe : null);
            StartWithWindows = _startup.IsEnabled();
            LastError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
        {
            LastError = $"“Start with Windows” could not be changed: {ex.Message}";
        }
        StateChanged?.Invoke();
    }

    public async Task CheckForUpdatesAsync()
    {
        if (IsConnected)
        {
            IpcResponse reply = await _ipc.SendAsync(new IpcRequest(IpcActions.CheckForUpdates), timeoutMs: 18000);
            if (reply.UpdateCheck is { } check) { LastUpdateCheck = check; StateChanged?.Invoke(); return; }
        }
        using UpdateChecker checker = new();
        LastUpdateCheck = await checker.CheckAsync(AppVersionInfo.CurrentVersion, AppVersionInfo.CurrentOsBuild);
        StateChanged?.Invoke();
    }

    public async Task ExportDiagnosticsAsync(bool includeWindowTitles)
    {
        if (IsConnected)
        {
            IpcResponse reply = await _ipc.SendAsync(new IpcRequest(IpcActions.ExportDiagnostics, Flag: includeWindowTitles), timeoutMs: 8000);
            if (reply.Ok && !string.IsNullOrWhiteSpace(reply.DiagnosticsZipPath)) { LastDiagnosticsZipPath = reply.DiagnosticsZipPath; LastError = null; StateChanged?.Invoke(); return; }
        }
        try
        {
            DiagnosticsSummary summary = new(
                DateTimeOffset.UtcNow, AppVersionInfo.CurrentVersion, Environment.OSVersion.VersionString,
                AppVersionInfo.CurrentOsBuild, Environment.ProcessorCount, false, _startup.IsEnabled(),
                includeWindowTitles, MonitorLayoutInspector.GetMonitors(), Warnings, _crashLogs.TryGetLatestSummary());
            LastDiagnosticsZipPath = DiagnosticsBundleExporter.Export(
                summary, CurrentSettings, [], new RecoveryJournal(), _crashLogs, new DiagnosticsExportOptions(includeWindowTitles));
            LastError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LastError = $"The report could not be saved: {ex.Message}"; }
        StateChanged?.Invoke();
    }

    public void OpenDownloadPage()
    {
        if (LastUpdateCheck is not { } check) { return; }
        OpenInWindows(check.DownloadPageUrl);
    }

    public void OpenDiagnosticsFolder()
    {
        Directory.CreateDirectory(DiagnosticsBundleExporter.DefaultOutputDirectory);
        OpenInWindows(DiagnosticsBundleExporter.DefaultOutputDirectory);
    }

    public void OpenSettingsJson()
    {
        _settingsStore.EnsureFileExists(CurrentSettings);
        OpenInWindows(_settingsStore.FilePath);
    }

    // Windows reports an error when no program can open this kind of file, or when a policy blocks it.
    private void OpenInWindows(string target)
    {
        try { using Process? p = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Win32Exception ex)
        {
            if (ex.NativeErrorCode == 1223) { return; } // The user cancelled a question from Windows.
            LastError = $"Windows could not open {target}: {ex.Message}";
            StateChanged?.Invoke();
        }
    }

    private Task SendSimpleActionAsync(string action, Guid? targetId = null)
    {
        int edit = _queue.LatestEdit;
        return _queue.RunAsync(() => SendActionNowAsync(action, targetId, edit));
    }

    private async Task SendActionNowAsync(string action, Guid? targetId, int edit)
    {
        IpcResponse reply = await _ipc.SendAsync(new IpcRequest(action, TargetId: targetId));
        if (reply.Ok && reply.Status is { } status)
        {
            IsConnected = true;
            AgentStatus = status;
            ShowSettings(status.EffectiveSettings, edit);
            Warnings = status.Warnings;
            LastError = null;
        }
        else
        {
            LastError = reply.Error ?? "Tabbed Window is not running.";
        }

        StateChanged?.Invoke();
    }
}
