using System.Diagnostics;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;

namespace TabbedWindow.Agent;

/// <summary>
/// Hosts Phase 2 hover-preview polling, tab-status snapshots, and Settings executable discovery
/// to keep <see cref="AgentHost"/> and <see cref="AgentRuntimeController"/> concise.
/// </summary>
internal static class AgentHostV1Bridge
{
    public const long HoverPreviewDwellMs = 350;

    public static void UpdateHoverPreview(
        TabHoverPreviewWindow preview,
        bool enabled,
        bool isDragging,
        AppState state,
        IReadOnlyDictionary<Guid, ITabStrip> strips)
    {
        if (!enabled || isDragging)
        {
            preview.Hide();
            return;
        }

        foreach ((Guid groupId, ITabStrip strip) in strips)
        {
            if (strip.GetHoveredInactiveTabForPreview(HoverPreviewDwellMs) is not { } hit) { continue; }
            TabGroup? group = state.FindGroupById(groupId);
            TabMember? member = group?.FindMember(hit.Identity);
            if (member is null) { continue; }
            if (preview.IsVisible && preview.CurrentSourceHwnd == hit.Identity.Hwnd) { return; }

            TabPreviewInfo info = new(
                hit.Identity.Hwnd,
                member.DisplayTitle,
                WindowEligibilityInspector.TryGetProcessName(hit.Identity.Hwnd) ?? string.Empty,
                member.IsMinimized || WindowInspector.IsWindowMinimized(hit.Identity.Hwnd),
                member.IsUnresponsive,
                member.IsPinned,
                member.AccentColorHex,
                member.AutoGroupedRuleName,
                strip.TitleBarColor);
            preview.Show(info, hit.TabScreenRect, member.Dpi);
            return;
        }

        preview.Hide();
    }

    public static AgentStatusSnapshot BuildStatusSnapshot(AgentHost host, AppSettings settings, IReadOnlyList<string> warnings)
    {
        List<ActiveGroupSummary> groups = new(host.State.Groups.Count);
        for (int g = 0; g < host.State.Groups.Count; g++)
        {
            TabGroup group = host.State.Groups[g];
            List<ActiveTabSummary> tabs = new(group.Members.Count);
            for (int m = 0; m < group.Members.Count; m++)
            {
                TabMember member = group.Members[m];
                tabs.Add(new ActiveTabSummary(
                    member.Identity.Hwnd,
                    member.DisplayTitle,
                    WindowEligibilityInspector.TryGetProcessName(member.Identity.Hwnd) ?? string.Empty,
                    member.Identity == group.ActiveWindow,
                    member.IsPinned,
                    member.IsUnresponsive,
                    member.AccentColorHex,
                    member.AutoGroupedRuleId,
                    member.AutoGroupedRuleName));
            }

            groups.Add(new ActiveGroupSummary(group.Id, group.DisplayMode, tabs));
        }

        return new AgentStatusSnapshot(
            Environment.ProcessId, host.IsPaused, groups.Count, settings, warnings, groups,
            AppVersionInfo.CurrentVersion, new StartupRegistration().IsEnabled());
    }

    public static string? LocateSettingsExecutable()
    {
        string besideAgent = Path.Combine(AppContext.BaseDirectory, "TabbedWindow.Settings.exe");
        if (File.Exists(besideAgent)) { return besideAgent; }

        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        for (int i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
        {
            string rel = Path.Combine(dir.FullName, "src", "TabbedWindow.Settings", "bin", "x64", "Release", "net10.0-windows10.0.26100.0", "win-x64", "TabbedWindow.Settings.exe");
            if (File.Exists(rel)) { return rel; }
            string dbg = Path.Combine(dir.FullName, "src", "TabbedWindow.Settings", "bin", "x64", "Debug", "net10.0-windows10.0.26100.0", "win-x64", "TabbedWindow.Settings.exe");
            if (File.Exists(dbg)) { return dbg; }
        }

        return null;
    }

    public static bool TryLaunchSettings(string? pipeName, string settingsPath, string? workspacesPath, string? page = null)
    {
        string? exe = LocateSettingsExecutable();
        if (exe is null) { return false; }

        ProcessStartInfo psi = new(exe) { UseShellExecute = false };
        if (!string.IsNullOrWhiteSpace(pipeName)) { psi.ArgumentList.Add("--pipe-name"); psi.ArgumentList.Add(pipeName); }
        if (!string.IsNullOrWhiteSpace(settingsPath)) { psi.ArgumentList.Add("--settings-path"); psi.ArgumentList.Add(settingsPath); }
        if (!string.IsNullOrWhiteSpace(workspacesPath)) { psi.ArgumentList.Add("--workspaces-path"); psi.ArgumentList.Add(workspacesPath); }
        if (!string.IsNullOrWhiteSpace(page)) { psi.ArgumentList.Add("--page"); psi.ArgumentList.Add(page); }
        using Process? proc = Process.Start(psi);
        return proc is not null;
    }

    private static void CloseOtherTabs(AgentHost host, AgentCommandExecutor executor, Guid groupId, WindowIdentity kept)
    {
        if (host.State.FindGroupById(groupId) is not { } group) { return; }
        if (group.ActiveWindow != kept)
        {
            host.RequestSwitch(groupId, kept);
            if (group.IsModalBlocked) { return; } // The switch did not happen, and the user now sees the open dialog.
        }

        foreach (TabMember other in group.Members.Where(m => m.Identity != kept && !m.IsPinned)) { executor.CloseTab(groupId, other.Identity); }
    }

    public static void DispatchContextAction(
        AgentHost host,
        AgentCommandExecutor executor,
        Guid groupId,
        WindowIdentity id,
        TabContextAction action,
        string? arg,
        Action<Guid, WindowIdentity>? onRename)
    {
        TabMember? member = host.State.FindGroupById(groupId)?.FindMember(id);
        if (member is null) { return; }
        switch (action)
        {
            case TabContextAction.TogglePin: host.SetTabPinned(groupId, id, !member.IsPinned); break;
            case TabContextAction.Rename: onRename?.Invoke(groupId, id); break;
            case TabContextAction.SetAccentColor: host.SetTabAccentColor(groupId, id, arg); break;
            case TabContextAction.ResetCustomStyle: host.ResetTabStyle(groupId, id); break;
            case TabContextAction.UndoAutoGroupAndDisableRule: host.UndoAutoGroup(groupId, id, disableRule: true); break;
            case TabContextAction.Detach: host.DetachTab(groupId, id); break;
            case TabContextAction.Close: if (!member.IsPinned) { executor.CloseTab(groupId, id); } break;
            case TabContextAction.CloseOthers: CloseOtherTabs(host, executor, groupId, id); break;
        }
    }
}
