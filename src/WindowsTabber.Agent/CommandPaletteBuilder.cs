using System.Globalization;
using WindowsTabber.Core;
using WindowsTabber.Strip;

namespace WindowsTabber.Agent;

internal sealed record PaletteMenuModel(List<PickerItem> Items, Dictionary<string, Action> Actions);

/// <summary>
/// Builds the searchable keyboard-first Command Palette items for Win+Alt+Space,
/// unifying tab jumping, tab customization, pinning, workspaces, and global controls.
/// </summary>
internal static class CommandPaletteBuilder
{
    public static PaletteMenuModel Build(
        AgentHost host,
        TabGroup? activeGroup,
        WorkspaceDocument workspaces,
        Action openGroupWith,
        Action<TabGroup, WindowIdentity> promptRename,
        Action<TabGroup> promptSaveWorkspace,
        Action<Guid> restoreWorkspace,
        Action<Guid, WindowIdentity, Guid> undoAutoGroupAndDisable,
        Action openSettings,
        Action reloadSettings,
        Action? exportDiagnostics = null)
    {
        List<PickerItem> items = [];
        Dictionary<string, Action> actions = [];
        void Add(string key, string title, string subtitle, Action action, bool highlighted = false)
        {
            items.Add(new PickerItem(key, title, subtitle, highlighted));
            actions[key] = action;
        }

        AddActiveGroupActions(host, activeGroup, promptRename, promptSaveWorkspace, undoAutoGroupAndDisable, Add);
        AddOpenTabs(host, Add);
        AddWorkspaceActions(workspaces, restoreWorkspace, Add);

        Add("global:group", "Group active window with…", "Global", openGroupWith);
        Add("global:pause", host.IsPaused ? "Resume new grouping" : "Pause new grouping", "Global", () => host.SetPaused(!host.IsPaused));
        Add("global:settings", "Open Settings…", "WinUI 3 Settings app", openSettings);
        Add("global:reload", "Reload settings", "Global", reloadSettings);
        if (exportDiagnostics is not null) { Add("global:diagnostics", "Export diagnostics bundle…", "Local redacted .zip", exportDiagnostics); }
        if (host.State.Groups.Count > 0)
        {
            Add("global:ungroup-all", "Ungroup all windows", "Global", host.UngroupAll);
        }

        return new PaletteMenuModel(items, actions);
    }

    private static void AddActiveGroupActions(
        AgentHost host,
        TabGroup? group,
        Action<TabGroup, WindowIdentity> promptRename,
        Action<TabGroup> promptSaveWorkspace,
        Action<Guid, WindowIdentity, Guid> undoAutoGroupAndDisable,
        Action<string, string, string, Action, bool> add)
    {
        if (group is null) { return; }
        TabMember active = group.ActiveMember;
        add("act:pin", active.IsPinned ? "Unpin active tab" : "Pin active tab", "Active tab", () => host.SetTabPinned(group.Id, active.Identity, !active.IsPinned), false);
        add("act:rename", "Rename active tab…", "Active tab", () => promptRename(group, active.Identity), false);
        if (!string.IsNullOrEmpty(active.CustomTitle) || !string.IsNullOrEmpty(active.AccentColorHex))
        {
            add("act:reset-style", "Reset tab title & color", "Active tab", () => host.ResetTabStyle(group.Id, active.Identity), false);
        }

        if (active.AutoGroupedRuleId is { } ruleId)
        {
            add("act:undo-rule", $"Undo auto-group & disable \"{active.AutoGroupedRuleName}\"", "Auto-group", () => undoAutoGroupAndDisable(group.Id, active.Identity, ruleId), false);
        }

        add("act:save-ws", "Save active group as workspace…", "Workspaces", () => promptSaveWorkspace(group), false);
        add("act:detach", "Detach active tab", "Active group", () => host.DetachTab(group.Id, active.Identity), false);
        add("act:ungroup", "Ungroup current group", "Active group", () => host.UngroupGroup(group.Id), false);
    }

    private static void AddOpenTabs(AgentHost host, Action<string, string, string, Action, bool> add)
    {
        for (int g = 0; g < host.State.Groups.Count; g++)
        {
            TabGroup group = host.State.Groups[g];
            for (int m = 0; m < group.Members.Count; m++)
            {
                TabMember member = group.Members[m];
                string key = $"tab:{g}:{member.Identity.Hwnd.ToString(CultureInfo.InvariantCulture)}";
                string badge = member.IsPinned ? "Pinned tab" : $"Group {g + 1}";
                Guid gid = group.Id;
                WindowIdentity target = member.Identity;
                add(key, member.DisplayTitle, badge, () => host.RequestSwitch(gid, target), member.Identity == group.ActiveWindow);
            }
        }
    }

    private static void AddWorkspaceActions(
        WorkspaceDocument workspaces,
        Action<Guid> restoreWorkspace,
        Action<string, string, string, Action, bool> add)
    {
        for (int i = 0; i < workspaces.Workspaces.Count; i++)
        {
            WorkspaceDefinition ws = workspaces.Workspaces[i];
            Guid id = ws.Id;
            add($"ws:{id:N}", $"Open workspace restore preview: {ws.Name}", $"{ws.Entries.Count} tabs", () => restoreWorkspace(id), false);
        }
    }
}
