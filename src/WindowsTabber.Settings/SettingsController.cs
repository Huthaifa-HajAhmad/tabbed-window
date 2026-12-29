using System.Diagnostics;
using WindowsTabber.Core;
using WindowsTabber.Platform;

namespace WindowsTabber.Settings;

/// <summary>
/// Connects the on-demand WinUI 3 Settings window to WindowsTabber.Agent over a same-user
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

    public async Task RefreshAsync()
    {
        SettingsLoadResult local = _settingsStore.LoadOrDefault();
        WorkspaceLoadResult wsLocal = _workspaceStore.LoadOrDefault();
        CurrentSettings = local.Settings;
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
            CurrentSettings = status.EffectiveSettings;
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

    public async Task ApplySettingsAsync(AppSettings updated)
    {
        SettingsValidationResult validated = AppSettingsValidator.Validate(updated);
        CurrentSettings = validated.Settings;
        Warnings = validated.Warnings;
        LastError = null;

        if (IsConnected || _hasExplicitPipe)
        {
            IpcResponse reply = await _ipc.SendAsync(new IpcRequest(IpcActions.ApplySettings, Settings: validated.Settings));
            if (reply.Ok && reply.Status is { } status)
            {
                IsConnected = true;
                AgentStatus = status;
                CurrentSettings = status.EffectiveSettings;
                Warnings = status.Warnings;
                StateChanged?.Invoke();
                return;
            }
        }

        try
        {
            _settingsStore.SaveAtomic(validated.Settings);
            IsConnected = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LastError = $"Could not save settings.json: {ex.Message}";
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
        else { LastError = reply.Error ?? "Agent must be running to save an active group."; }
        StateChanged?.Invoke();
    }

    public async Task<WorkspaceRestorePlan?> PreviewWorkspaceRestoreAsync(Guid workspaceId)
    {
        IpcResponse reply = await _ipc.SendAsync(new IpcRequest(IpcActions.PreviewWorkspaceRestore, TargetId: workspaceId));
        if (reply.Ok && reply.RestorePlan is { } plan) { LastError = null; return plan; }
        LastError = reply.Error ?? "Could not preview workspace restore (is the agent running?).";
        StateChanged?.Invoke();
        return null;
    }

    public async Task RestoreWorkspaceAsync(Guid workspaceId, IReadOnlyList<int> launchIndices)
    {
        IpcResponse reply = await _ipc.SendAsync(new IpcRequest(IpcActions.RestoreWorkspace, TargetId: workspaceId, LaunchEntryIndices: launchIndices));
        if (reply.Ok && reply.Status is { } status) { AgentStatus = status; LastError = null; }
        else { LastError = reply.Error ?? "Could not restore workspace."; }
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
            string agentExe = Path.Combine(AppContext.BaseDirectory, "WindowsTabber.Agent.exe");
            if (enabled && !File.Exists(agentExe))
            {
                StartWithWindows = _startup.IsEnabled();
                LastError = "Could not locate WindowsTabber.Agent.exe next to Settings; start the agent or use the installed copy.";
                StateChanged?.Invoke();
                return;
            }

            _startup.SetEnabled(enabled, enabled ? agentExe : null);
            StartWithWindows = _startup.IsEnabled();
            LastError = null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FileNotFoundException)
        {
            LastError = $"Could not update Start with Windows: {ex.Message}";
        }
        StateChanged?.Invoke();
    }

    public async Task CheckForUpdatesAsync()
    {
        if (IsConnected)
        {
            IpcResponse reply = await _ipc.SendAsync(new IpcRequest(IpcActions.CheckForUpdates), timeoutMs: 18000);
            if (reply.UpdateCheck is { } check) { LastUpdateCheck = check; LastError = reply.Ok ? null : reply.Error; StateChanged?.Invoke(); return; }
        }
        using UpdateChecker checker = new();
        LastUpdateCheck = await checker.CheckAsync(AppVersionInfo.CurrentVersion, AppVersionInfo.CurrentOsBuild);
        LastError = LastUpdateCheck.Succeeded ? null : LastUpdateCheck.Message;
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
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { LastError = $"Could not export diagnostics bundle: {ex.Message}"; }
        StateChanged?.Invoke();
    }

    public static void OpenDiagnosticsFolder()
    {
        Directory.CreateDirectory(DiagnosticsBundleExporter.DefaultOutputDirectory);
        using Process? p = Process.Start(new ProcessStartInfo(DiagnosticsBundleExporter.DefaultOutputDirectory) { UseShellExecute = true });
    }

    public void OpenSettingsJson()
    {
        _settingsStore.EnsureFileExists(CurrentSettings);
        using Process? p = Process.Start(new ProcessStartInfo(_settingsStore.FilePath) { UseShellExecute = true });
    }

    private async Task SendSimpleActionAsync(string action, Guid? targetId = null)
    {
        IpcResponse reply = await _ipc.SendAsync(new IpcRequest(action, TargetId: targetId));
        if (reply.Ok && reply.Status is { } status)
        {
            IsConnected = true;
            AgentStatus = status;
            CurrentSettings = status.EffectiveSettings;
            Warnings = status.Warnings;
            LastError = null;
        }
        else
        {
            LastError = reply.Error ?? "Agent is not running.";
        }

        StateChanged?.Invoke();
    }
}
