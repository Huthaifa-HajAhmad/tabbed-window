using System.Runtime.InteropServices;

namespace TabbedWindow.Strip;

/// <summary>Win32 structs and functions that only <see cref="ThemedMenu"/> needs.</summary>
internal static unsafe class ThemedMenuNative
{
    [StructLayout(LayoutKind.Sequential)] public struct MenuInfo { public uint Size, Mask, Style, MaxHeight; public nint Background; public uint ContextHelpId; public nuint MenuData; }
    [StructLayout(LayoutKind.Sequential)] public struct MenuItemInfo { public uint Size, Mask, Type, State, Id; public nint SubMenu, CheckedBitmap, UncheckedBitmap; public nuint ItemData; public char* Text; public uint TextLength; public nint ItemBitmap; }

    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint CreatePopupMenu();
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool SetMenuInfo(nint menu, MenuInfo* info);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool InsertMenuItemW(nint menu, uint position, bool byPosition, MenuItemInfo* item);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern uint GetMenuState(nint menu, uint position, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint hwnd, nint parameters);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool PostMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint MonitorFromPoint(SearchablePickerNative.NativePoint point, uint flags);
    [DllImport("shcore.dll", ExactSpelling = true)] public static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern int ExcludeClipRect(nint hdc, int left, int top, int right, int bottom);
}
