using System.Runtime.InteropServices;
using WindowsTabber.Core;

namespace WindowsTabber.Strip;

/// <summary>
/// Displays the native right-click context menu for an individual tab (Pin/Unpin, Rename,
/// per-tab Accent Color presets, Reset, Undo auto-group, Detach, Close).
/// </summary>
internal static class StripTabContextMenu
{
    private const uint MfString = 0x0000, MfPopup = 0x0010, MfSeparator = 0x0800, MfGrayed = 0x0001, MfChecked = 0x0008;
    private const uint TpmReturnCmd = 0x0100, TpmNonotify = 0x0080;
    private const uint WmNull = 0x0000;

    private const uint IdTogglePin = 1;
    private const uint IdRename = 2;
    private const uint IdResetStyle = 3;
    private const uint IdUndoAutoGroup = 4;
    private const uint IdDetach = 5;
    private const uint IdClose = 6;
    private const uint IdColorDefault = 100;
    private const uint IdColorBase = 101;

    public static (TabContextAction Action, string? Argument)? Show(nint ownerHwnd, int screenX, int screenY, TabStripItem item)
    {
        nint menu = CreatePopupMenu();
        nint colorMenu = CreatePopupMenu();
        if (menu == 0 || colorMenu == 0)
        {
            if (colorMenu != 0) { _ = DestroyMenu(colorMenu); }
            if (menu != 0) { _ = DestroyMenu(menu); }
            return null;
        }

        try
        {
            BuildColorMenu(colorMenu, item.AccentColorHex);
            BuildMainMenu(menu, colorMenu, item);
            _ = SetForegroundWindow(ownerHwnd);
            uint cmd = TrackPopupMenuEx(menu, TpmReturnCmd | TpmNonotify, screenX, screenY, ownerHwnd, 0);
            _ = PostMessageW(ownerHwnd, WmNull, 0, 0);
            return MapCommand(cmd);
        }
        finally
        {
            _ = DestroyMenu(colorMenu);
            _ = DestroyMenu(menu);
        }
    }

    private static void BuildColorMenu(nint colorMenu, string? currentHex)
    {
        uint defFlags = MfString | (string.IsNullOrEmpty(currentHex) ? MfChecked : 0u);
        _ = AppendMenuW(colorMenu, defFlags, IdColorDefault, "Default");
        for (int i = 0; i < TabColorValidator.Presets.Count; i++)
        {
            TabColorPreset p = TabColorValidator.Presets[i];
            bool active = string.Equals(currentHex, p.Hex, StringComparison.OrdinalIgnoreCase);
            _ = AppendMenuW(colorMenu, MfString | (active ? MfChecked : 0u), IdColorBase + (uint)i, p.Name);
        }
    }

    private static void BuildMainMenu(nint menu, nint colorMenu, TabStripItem item)
    {
        _ = AppendMenuW(menu, MfString, IdTogglePin, item.IsPinned ? "Unpin tab" : "Pin tab");
        _ = AppendMenuW(menu, MfString, IdRename, "Rename tab…");
        _ = AppendMenuW(menu, MfPopup, (nuint)colorMenu, "Tab accent color");
        _ = AppendMenuW(menu, MfString, IdResetStyle, "Reset title && color");
        if (!string.IsNullOrWhiteSpace(item.AutoGroupedRuleName))
        {
            string safeRule = item.AutoGroupedRuleName.Replace("&", "&&", StringComparison.Ordinal);
            _ = AppendMenuW(menu, MfSeparator, 0, null);
            _ = AppendMenuW(menu, MfString, IdUndoAutoGroup, $"Undo auto-group && disable \"{safeRule}\"");
        }

        _ = AppendMenuW(menu, MfSeparator, 0, null);
        _ = AppendMenuW(menu, MfString, IdDetach, "Detach to separate window");
        _ = AppendMenuW(menu, MfString | (item.IsPinned ? MfGrayed : 0u), IdClose, item.IsPinned ? "Close tab (unpin first)" : "Close tab");
    }

    private static (TabContextAction Action, string? Argument)? MapCommand(uint cmd)
    {
        if (cmd == IdTogglePin) { return (TabContextAction.TogglePin, null); }
        if (cmd == IdRename) { return (TabContextAction.Rename, null); }
        if (cmd == IdResetStyle) { return (TabContextAction.ResetCustomStyle, null); }
        if (cmd == IdUndoAutoGroup) { return (TabContextAction.UndoAutoGroupAndDisableRule, null); }
        if (cmd == IdDetach) { return (TabContextAction.Detach, null); }
        if (cmd == IdClose) { return (TabContextAction.Close, null); }
        if (cmd == IdColorDefault) { return (TabContextAction.SetAccentColor, null); }
        int colorIdx = (int)(cmd - IdColorBase);
        if (colorIdx >= 0 && colorIdx < TabColorValidator.Presets.Count)
        {
            return (TabContextAction.SetAccentColor, TabColorValidator.Presets[colorIdx].Hex);
        }

        return null;
    }

    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string? text);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint hwnd, nint tpm);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool PostMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);
}
