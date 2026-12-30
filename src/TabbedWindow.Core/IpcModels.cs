namespace TabbedWindow.Core;

/// <summary>
/// Strict named-pipe action names shared between TabbedWindow.Agent and TabbedWindow.Settings.
/// No arbitrary shell or script execution commands are allowed.
/// </summary>
public static class IpcActions
{
    public const string Ping = "ping";
    public const string GetStatus = "get_status";
    public const string ApplySettings = "apply_settings";
    public const string ReloadSettings = "reload_settings";
    public const string TogglePause = "toggle_pause";
    public const string UngroupAll = "ungroup_all";
    public const string UngroupGroup = "ungroup_group";
    public const string GetWorkspaces = "get_workspaces";
    public const string SaveActiveWorkspace = "save_active_workspace";
    public const string PreviewWorkspaceRestore = "preview_workspace_restore";
    public const string RestoreWorkspace = "restore_workspace";
    public const string DeleteWorkspace = "delete_workspace";
    public const string DisableAutoGroupRule = "disable_auto_group_rule";
    public const string HealthCheck = "health_check";
    public const string ExportDiagnostics = "export_diagnostics";
    public const string CheckForUpdates = "check_for_updates";
    public const string GetStartupState = "get_startup_state";
    public const string SetStartupState = "set_startup_state";
    public const string GetActivity = "get_activity";
}

public sealed record IpcRequest(
    string Action,
    AppSettings? Settings = null,
    Guid? TargetId = null,
    string? Name = null,
    IReadOnlyList<int>? LaunchEntryIndices = null,
    bool? Flag = null,
    long? AfterId = null);

public sealed record ActiveTabSummary(
    long Hwnd,
    string DisplayTitle,
    string ProcessName,
    bool IsActive,
    bool IsPinned,
    bool IsUnresponsive,
    string? AccentColorHex,
    Guid? AutoGroupedRuleId,
    string? AutoGroupedRuleName);

public sealed record ActiveGroupSummary(
    Guid GroupId,
    GroupDisplayMode DisplayMode,
    IReadOnlyList<ActiveTabSummary> Tabs);

public sealed record AgentStatusSnapshot(
    int AgentPid,
    bool IsPaused,
    int ActiveGroupCount,
    AppSettings EffectiveSettings,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<ActiveGroupSummary> Groups,
    string AppVersion = "1.0.0",
    bool StartWithWindows = false);

public sealed record IpcResponse(
    bool Ok,
    string? Error = null,
    AgentStatusSnapshot? Status = null,
    WorkspaceDocument? Workspaces = null,
    WorkspaceRestorePlan? RestorePlan = null,
    string? DiagnosticsZipPath = null,
    UpdateCheckResult? UpdateCheck = null,
    bool? StartupEnabled = null,
    IReadOnlyList<ActivityEntry>? Activity = null);
