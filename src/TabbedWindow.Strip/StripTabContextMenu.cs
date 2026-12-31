using TabbedWindow.Core;

namespace TabbedWindow.Strip;

/// <summary>The right-click menu of one tab: pin, rename, color, take out of the group and close.</summary>
internal static class StripTabContextMenu
{
    private const int IdTogglePin = 1, IdRename = 2, IdResetStyle = 3, IdUndoAutoGroup = 4, IdDetach = 5, IdClose = 6, IdCloseOthers = 7;
    private const int IdColorDefault = 100, IdColorBase = 101;

    public static (TabContextAction Action, string? Argument)? Show(StripVisualOptions options, RgbColor? titleBarColor, int screenX, int screenY, TabStripItem item, bool hasOthersToClose) =>
        MapCommand(ThemedMenu.Show(options, BuildEntries(item, hasOthersToClose), screenX, screenY, SearchablePickerNative.GetForegroundWindow(), titleBarColor: titleBarColor, matchesStrip: true));

    private static List<MenuEntry> BuildEntries(TabStripItem item, bool hasOthersToClose)
    {
        List<MenuEntry> entries =
        [
            new(IdTogglePin, item.IsPinned ? "Unpin tab" : "Pin tab", item.IsPinned ? "\uE77A" : "\uE718"),
            new(IdRename, "Rename tab…", "\uE8AC"),
            new(0, "Tab color", "\uE790", Children: BuildColors(item.AccentColorHex)),
            new(IdResetStyle, "Reset name and color", "\uE7A7")
        ];
        if (!string.IsNullOrWhiteSpace(item.AutoGroupedRuleName))
        {
            entries.Add(MenuEntry.Separator);
            entries.Add(new(IdUndoAutoGroup, $"Take out and turn off rule \"{item.AutoGroupedRuleName}\"", "\uE711"));
        }

        entries.Add(MenuEntry.Separator);
        entries.Add(new(IdDetach, "Take out of the group", "\uE8A7"));
        entries.Add(new(IdClose, item.IsPinned ? "Close tab (unpin first)" : "Close tab", "\uE8BB", IsEnabled: !item.IsPinned));
        entries.Add(new(IdCloseOthers, "Close other tabs", IsEnabled: hasOthersToClose));
        return entries;
    }

    private static List<MenuEntry> BuildColors(string? currentHex)
    {
        List<MenuEntry> colors = [new(IdColorDefault, "Default", IsChecked: string.IsNullOrEmpty(currentHex))];
        for (int i = 0; i < TabColorValidator.Presets.Count; i++)
        {
            TabColorPreset preset = TabColorValidator.Presets[i];
            bool isCurrent = string.Equals(currentHex, preset.Hex, StringComparison.OrdinalIgnoreCase);
            colors.Add(new(IdColorBase + i, preset.Name, IsChecked: isCurrent, SwatchHex: preset.Hex));
        }

        return colors;
    }

    private static (TabContextAction Action, string? Argument)? MapCommand(int id) => id switch
    {
        IdTogglePin => (TabContextAction.TogglePin, null),
        IdRename => (TabContextAction.Rename, null),
        IdResetStyle => (TabContextAction.ResetCustomStyle, null),
        IdUndoAutoGroup => (TabContextAction.UndoAutoGroupAndDisableRule, null),
        IdDetach => (TabContextAction.Detach, null),
        IdClose => (TabContextAction.Close, null),
        IdCloseOthers => (TabContextAction.CloseOthers, null),
        IdColorDefault => (TabContextAction.SetAccentColor, null),
        >= IdColorBase => (TabContextAction.SetAccentColor, TabColorValidator.Presets[id - IdColorBase].Hex),
        _ => null
    };
}
