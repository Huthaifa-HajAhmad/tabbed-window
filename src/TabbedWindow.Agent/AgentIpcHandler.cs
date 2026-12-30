using System.Collections.Concurrent;
using TabbedWindow.Core;
using TabbedWindow.Platform;

namespace TabbedWindow.Agent;

/// <summary>
/// Marshals incoming named-pipe IPC requests onto the Agent's single STA UI thread via a
/// lock-free queue and a private WM_APP wake message so there is zero background polling overhead.
/// </summary>
internal sealed class AgentIpcHandler
{
    private readonly ConcurrentQueue<(IpcRequest Request, TaskCompletionSource<IpcResponse> Reply, CancellationToken Ct)> _queue = new();
    private readonly Action _wakeUiThread;
    private readonly AgentHost _host;
    private readonly SettingsStore _settingsStore;
    private readonly WorkspaceRestoreCoordinator _workspaces;
    private readonly Func<AgentStatusSnapshot> _getStatus;
    private readonly Action<AppSettings> _applySettings;
    private readonly Action _reloadSettings;
    private readonly Action<Guid> _disableRule;
    private readonly Func<bool, string> _exportDiagnostics;
    private readonly StartupRegistration _startup;
    private readonly Func<CancellationToken, Task<UpdateCheckResult>> _checkUpdates;
    private readonly Func<long, IReadOnlyList<ActivityEntry>> _readActivity;

    public int HandledCount { get; private set; }

    public AgentIpcHandler(
        Action wakeUiThread,
        AgentHost host,
        SettingsStore settingsStore,
        WorkspaceRestoreCoordinator workspaces,
        Func<AgentStatusSnapshot> getStatus,
        Action<AppSettings> applySettings,
        Action reloadSettings,
        Action<Guid> disableRule,
        Func<bool, string>? exportDiagnostics = null,
        StartupRegistration? startup = null,
        Func<CancellationToken, Task<UpdateCheckResult>>? checkUpdates = null,
        Func<long, IReadOnlyList<ActivityEntry>>? readActivity = null)
    {
        _wakeUiThread = wakeUiThread;
        _host = host;
        _settingsStore = settingsStore;
        _workspaces = workspaces;
        _getStatus = getStatus;
        _applySettings = applySettings;
        _reloadSettings = reloadSettings;
        _disableRule = disableRule;
        _exportDiagnostics = exportDiagnostics ?? (_ => string.Empty);
        _startup = startup ?? new StartupRegistration();
        _checkUpdates = checkUpdates ?? AgentReleaseBridge.CheckForUpdatesAsync;
        _readActivity = readActivity ?? (_ => []);
    }

    public Task<IpcResponse> HandleAsync(IpcRequest request, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) { return Task.FromCanceled<IpcResponse>(ct); }
        if (request.Action == IpcActions.CheckForUpdates)
        {
            return HandleCheckForUpdatesAsync(ct);
        }

        TaskCompletionSource<IpcResponse> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Enqueue((request, tcs, ct));
        _wakeUiThread();
        return tcs.Task.WaitAsync(ct);
    }

    private async Task<IpcResponse> HandleCheckForUpdatesAsync(CancellationToken ct)
    {
        UpdateCheckResult check = await _checkUpdates(ct).WaitAsync(ct).ConfigureAwait(false);
        return new IpcResponse(check.Succeeded, check.Succeeded ? null : check.Message, UpdateCheck: check);
    }

    public void DrainOnUiThread()
    {
        while (_queue.TryDequeue(out var work))
        {
            if (work.Ct.IsCancellationRequested)
            {
                work.Reply.TrySetCanceled(work.Ct);
                continue;
            }

            try
            {
                work.Reply.TrySetResult(ExecuteOnUiThread(work.Request));
                HandledCount++;
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
            {
                work.Reply.TrySetResult(new IpcResponse(false, ex.Message));
            }
        }
    }

    private IpcResponse ExecuteOnUiThread(IpcRequest req) => req.Action switch
    {
        IpcActions.Ping => new IpcResponse(true, Status: _getStatus()),
        IpcActions.HealthCheck => new IpcResponse(true, Status: _getStatus()),
        IpcActions.GetStatus => new IpcResponse(true, Status: _getStatus()),
        IpcActions.ApplySettings => HandleApplySettings(req.Settings),
        IpcActions.ReloadSettings => HandleReload(),
        IpcActions.TogglePause => HandleTogglePause(),
        IpcActions.UngroupAll => HandleUngroupAll(),
        IpcActions.UngroupGroup => HandleUngroupGroup(req.TargetId),
        IpcActions.GetWorkspaces => new IpcResponse(true, Workspaces: _workspaces.Store.LoadOrDefault().Document),
        IpcActions.SaveActiveWorkspace => HandleSaveWorkspace(req.TargetId, req.Name),
        IpcActions.PreviewWorkspaceRestore => HandlePreviewWorkspace(req.TargetId),
        IpcActions.RestoreWorkspace => HandleRestoreWorkspace(req.TargetId, req.LaunchEntryIndices),
        IpcActions.DeleteWorkspace => HandleDeleteWorkspace(req.TargetId),
        IpcActions.DisableAutoGroupRule => HandleDisableRule(req.TargetId),
        IpcActions.ExportDiagnostics => HandleExportDiagnostics(req.Flag ?? false),
        IpcActions.GetStartupState => new IpcResponse(true, StartupEnabled: _startup.IsEnabled()),
        IpcActions.GetActivity => new IpcResponse(true, Activity: _readActivity(req.AfterId ?? 0)),
        IpcActions.SetStartupState => HandleSetStartup(req.Flag ?? false),
        _ => new IpcResponse(false, $"Unsupported IPC action '{req.Action}'.")
    };

    private IpcResponse HandleExportDiagnostics(bool includeWindowTitles)
    {
        string path = _exportDiagnostics(includeWindowTitles);
        return string.IsNullOrWhiteSpace(path)
            ? new IpcResponse(false, "Diagnostics export is not available.")
            : new IpcResponse(true, DiagnosticsZipPath: path);
    }

    private IpcResponse HandleSetStartup(bool enabled)
    {
        _startup.SetEnabled(enabled);
        return new IpcResponse(true, StartupEnabled: _startup.IsEnabled());
    }

    private IpcResponse HandleApplySettings(AppSettings? raw)
    {
        if (raw is null) { return new IpcResponse(false, "Missing settings payload."); }
        SettingsValidationResult validated = AppSettingsValidator.Validate(raw);
        _settingsStore.SaveAtomic(validated.Settings);
        _applySettings(validated.Settings);
        return new IpcResponse(true, Status: _getStatus());
    }

    private IpcResponse HandleReload() { _reloadSettings(); return new IpcResponse(true, Status: _getStatus()); }

    private IpcResponse HandleTogglePause() { _host.SetPaused(!_host.IsPaused); return new IpcResponse(true, Status: _getStatus()); }

    private IpcResponse HandleUngroupAll() { _host.UngroupAll(); return new IpcResponse(true, Status: _getStatus()); }

    private IpcResponse HandleUngroupGroup(Guid? groupId)
    {
        if (groupId is not { } id || _host.State.FindGroupById(id) is null) { return new IpcResponse(false, "Group not found."); }
        _host.UngroupGroup(id);
        return new IpcResponse(true, Status: _getStatus());
    }

    private IpcResponse HandleSaveWorkspace(Guid? groupId, string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) { return new IpcResponse(false, "Workspace name is required."); }
        TabGroup? group = groupId is { } id ? _host.State.FindGroupById(id) : _host.State.FindLastUsedGroup();
        if (group is null) { return new IpcResponse(false, "No active group to save."); }
        WorkspaceDocument doc = _workspaces.SaveGroupAsWorkspace(name, group);
        return new IpcResponse(true, Workspaces: doc);
    }

    private IpcResponse HandlePreviewWorkspace(Guid? workspaceId)
    {
        if (workspaceId is not { } id) { return new IpcResponse(false, "Workspace ID is required."); }
        WorkspaceRestorePlan? plan = _workspaces.BuildRestorePlan(id);
        return plan is null ? new IpcResponse(false, "Workspace not found.") : new IpcResponse(true, RestorePlan: plan);
    }

    private IpcResponse HandleRestoreWorkspace(Guid? workspaceId, IReadOnlyList<int>? launchIndices)
    {
        if (workspaceId is not { } id) { return new IpcResponse(false, "Workspace ID is required."); }
        HashSet<int>? set = launchIndices is null ? null : [.. launchIndices];
        (bool ok, string? error) = _workspaces.StartRestore(id, set);
        return ok ? new IpcResponse(true, Status: _getStatus()) : new IpcResponse(false, error);
    }

    private IpcResponse HandleDeleteWorkspace(Guid? workspaceId)
    {
        if (workspaceId is not { } id) { return new IpcResponse(false, "Workspace ID is required."); }
        return new IpcResponse(true, Workspaces: _workspaces.Store.Delete(id));
    }

    private IpcResponse HandleDisableRule(Guid? ruleId)
    {
        if (ruleId is not { } id) { return new IpcResponse(false, "Rule ID is required."); }
        _disableRule(id);
        return new IpcResponse(true, Status: _getStatus());
    }
}
