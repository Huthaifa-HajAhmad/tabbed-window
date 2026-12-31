using System.Globalization;
using TabbedWindow.Core;
using TabbedWindow.Strip;

namespace TabbedWindow.Agent;

internal sealed record PaletteMenuModel(List<PickerItem> Items, Dictionary<string, Action> Actions);

/// <summary>What the palette can do. The runtime controller and picker coordinator supply these.</summary>
internal sealed record PaletteActions(
    Action GroupWith,
    Action<TabGroup, WindowIdentity> RenameTab,
    Action<TabGroup> SaveWorkspace,
    Action<string?> OpenSettings,
    Action ReloadSettings,
    Action ExportDiagnostics);

/// <summary>
/// Builds the rows of the command palette: open tabs first, then actions for the current tab,
/// saved workspaces and general commands.
/// </summary>
internal sealed class CommandPaletteBuilder(AgentHost host, HotkeyConfig hotkeys, PaletteActions actions)
{
    private readonly List<PickerItem> _items = [];
    private readonly Dictionary<string, Action> _actions = [];

    public PaletteMenuModel Build(TabGroup? activeGroup, WorkspaceDocument workspaces)
    {
        AddOpenTabs(activeGroup);
        if (activeGroup is not null) { AddCurrentTabActions(activeGroup); }
        AddWorkspaces(workspaces);
        AddCommands();
        return new PaletteMenuModel(_items, _actions);
    }

    private void AddOpenTabs(TabGroup? activeGroup)
    {
        for (int g = 0; g < host.State.Groups.Count; g++)
        {
            TabGroup group = host.State.Groups[g];
            foreach (TabMember member in group.Members)
            {
                WindowIdentity target = member.Identity;
                bool isCurrent = group.Id == activeGroup?.Id && target == group.ActiveWindow;
                string key = $"tab:{target.Hwnd.ToString(CultureInfo.InvariantCulture)}";
                _items.Add(new PickerItem(key, member.DisplayTitle, DescribeTab(member, g, isCurrent), isCurrent, "Open tabs", Icon: () => host.GetIcon(target.Hwnd)));
                _actions[key] = () => host.RequestSwitch(group.Id, target);
            }
        }
    }

    private string DescribeTab(TabMember member, int groupIndex, bool isCurrent)
    {
        if (isCurrent) { return "Current"; }
        if (member.IsUnresponsive) { return "Not responding"; }
        if (host.State.Groups.Count > 1) { return $"Group {groupIndex + 1}"; }
        return member.IsPinned ? "Pinned" : string.Empty;
    }

    private void AddCurrentTabActions(TabGroup group)
    {
        const string section = "This tab";
        TabMember tab = group.ActiveMember;
        WindowIdentity id = tab.Identity;
        Add(section, "act:pin", tab.IsPinned ? "\uE77A" : "\uE718", tab.IsPinned ? "Unpin this tab" : "Pin this tab", "", () => host.SetTabPinned(group.Id, id, !tab.IsPinned));
        Add(section, "act:rename", "\uE8AC", "Rename this tab…", "", () => actions.RenameTab(group, id));
        if (!string.IsNullOrEmpty(tab.CustomTitle) || !string.IsNullOrEmpty(tab.AccentColorHex))
        {
            Add(section, "act:reset-style", "\uE7A7", "Reset name and color", "", () => host.ResetTabStyle(group.Id, id));
        }

        if (tab.AutoGroupedRuleId is not null)
        {
            Add(section, "act:undo-rule", "\uE7A7", $"Take out and turn off rule \"{tab.AutoGroupedRuleName}\"", "", () => host.UndoAutoGroup(group.Id, id, disableRule: true));
        }

        Add(section, "act:detach", "\uE8A7", "Take this tab out of the group", hotkeys.DetachTab, () => host.DetachTab(group.Id, id));
        Add(section, "act:save-ws", "\uE74E", "Save these tabs as a workspace…", "", () => actions.SaveWorkspace(group));
        Add(section, "act:ungroup", "\uE711", "Ungroup these tabs", hotkeys.UngroupGroup, () => host.UngroupGroup(group.Id));
    }

    private void AddWorkspaces(WorkspaceDocument workspaces)
    {
        foreach (WorkspaceDefinition workspace in workspaces.Workspaces)
        {
            string count = Plural.Of(workspace.Entries.Count, "tab");
            Add("Workspaces", $"ws:{workspace.Id:N}", "\uE8B7", $"Open \"{workspace.Name}\"…", count, () => actions.OpenSettings("workspaces"));
        }
    }

    private void AddCommands()
    {
        const string section = "Commands";
        Add(section, "global:group", "\uE710", "Group this window with…", hotkeys.GroupWith, actions.GroupWith);
        Add(section, "global:pause", host.IsPaused ? "\uE768" : "\uE769", host.IsPaused ? "Resume grouping" : "Pause grouping", "", () => host.SetPaused(!host.IsPaused));
        if (host.State.Groups.Count > 0) { Add(section, "global:ungroup-all", "\uE711", "Ungroup all windows", "", host.UngroupAll); }
        if (!host.IsPaused && host.CanReopenGroup) { Add(section, "global:reopen", "\uE7A7", "Reopen last group", hotkeys.ReopenGroup, host.ReopenLastGroup); }
        Add(section, "global:theme", "\uE790", "Change theme…", "", () => actions.OpenSettings("appearance"));
        Add(section, "global:settings", "\uE713", "Settings", "", () => actions.OpenSettings(null));
        Add(section, "global:log", "\uE81C", "Activity log", "", () => actions.OpenSettings("log"));
        Add(section, "global:reload", "\uE72C", "Reload the settings file", "", actions.ReloadSettings);
        Add(section, "global:diagnostics", "\uE9D9", "Save a problem report…", "", actions.ExportDiagnostics);
    }

    private void Add(string section, string key, string glyph, string title, string hint, Action action)
    {
        _items.Add(new PickerItem(key, title, hint, false, section, glyph));
        _actions[key] = action;
    }
}
