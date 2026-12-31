using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;

namespace TabbedWindow.Agent;

/// <summary>The menu of the icon next to the clock.</summary>
internal static class TrayMenu
{
    private const int MaxWarnings = 2;

    public static TrayCommand? Show(TrayMenuSnapshot snapshot, StripVisualOptions options, nint appWindow, bool canReopenGroup, int x, int y)
    {
        int id = ThemedMenu.Show(options, BuildEntries(snapshot, appWindow != 0, canReopenGroup), x, y, returnFocusTo: appWindow, openUpward: true);
        return id == 0 ? null : (TrayCommand)id;
    }

    public static List<MenuEntry> BuildEntries(TrayMenuSnapshot snapshot, bool hasAppWindow, bool canReopenGroup)
    {
        bool hasGroups = snapshot.GroupCount > 0, isPaused = snapshot.IsPaused;
        string status = isPaused ? "Grouping is paused" : hasGroups ? $"{Plural.Of(snapshot.GroupCount, "group")} open" : "No groups yet";
        return
        [
            MenuEntry.Label(status),
            .. snapshot.Warnings.Take(MaxWarnings).Select(w => MenuEntry.Label(w, "\uE7BA")),
            MenuEntry.Separator,
            Entry(TrayCommand.CommandPalette, "Search tabs and commands…", "\uE721"),
            Entry(TrayCommand.GroupWith, "Group this window with…", "\uE710", !isPaused && hasAppWindow),
            Entry(TrayCommand.SaveWorkspace, "Save tabs as a workspace…", "\uE74E", hasGroups),
            Entry(TrayCommand.TogglePause, isPaused ? "Resume grouping" : "Pause grouping", isPaused ? "\uE768" : "\uE769"),
            Entry(TrayCommand.UngroupAll, "Ungroup all windows", "\uE711", hasGroups),
            Entry(TrayCommand.ReopenGroup, "Reopen last group", "\uE7A7", !isPaused && canReopenGroup),
            MenuEntry.Separator,
            Entry(TrayCommand.OpenSettings, "Settings", "\uE713"),
            Entry(TrayCommand.OpenActivityLog, "Activity log", "\uE81C"),
            Entry(TrayCommand.OpenSettingsJson, "Open the settings file", "\uE8A5"),
            Entry(TrayCommand.ReloadSettings, "Reload the settings file", "\uE72C"),
            Entry(TrayCommand.ExportDiagnostics, "Save a problem report…", "\uE9D9"),
            MenuEntry.Separator,
            Entry(TrayCommand.Exit, "Exit", "\uE7E8")
        ];
    }

    private static MenuEntry Entry(TrayCommand command, string text, string glyph, bool isEnabled = true) => new((int)command, text, glyph, isEnabled);
}
