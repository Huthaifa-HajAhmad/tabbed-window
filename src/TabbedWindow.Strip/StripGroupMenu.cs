using TabbedWindow.Core;

namespace TabbedWindow.Strip;

/// <summary>The right-click menu of the strip itself. Its commands concern the whole group.</summary>
internal static class StripGroupMenu
{
    public static GroupAction? Show(StripVisualOptions options, RgbColor? titleBarColor, int screenX, int screenY, TabStripViewModel group)
    {
        int id = ThemedMenu.Show(options, BuildEntries(group), screenX, screenY, SearchablePickerNative.GetForegroundWindow(), titleBarColor: titleBarColor, matchesStrip: true);
        return id == 0 ? null : (GroupAction)id;
    }

    private static List<MenuEntry> BuildEntries(TabStripViewModel group) =>
    [
        Entry(GroupAction.AddWindow, "Add a window…", "\uE710"),
        Entry(GroupAction.ShowAllTabs, "Search these tabs…", "\uE721"),
        MenuEntry.Separator,
        group.IsGroupMaximized ? Entry(GroupAction.ToggleMaximize, "Restore size", "\uE923") : Entry(GroupAction.ToggleMaximize, "Maximize", "\uE922"),
        Entry(GroupAction.SaveWorkspace, "Save as a workspace…", "\uE74E"),
        Entry(GroupAction.OpenAppearance, "Change the look…", "\uE790"),
        MenuEntry.Separator,
        Entry(GroupAction.Ungroup, "Ungroup these windows", "\uE711")
    ];

    private static MenuEntry Entry(GroupAction action, string text, string glyph) => new((int)action, text, glyph);
}
