using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TabbedWindow.Core;
using static TabbedWindow.Strip.SearchablePickerNative;
using static TabbedWindow.Strip.ThemedMenuNative;

namespace TabbedWindow.Strip;

/// <summary>One row of a <see cref="ThemedMenu"/>. An id of 0 means that the row does nothing.</summary>
public sealed record MenuEntry(int Id, string Text, string Glyph = "", bool IsEnabled = true, bool IsChecked = false, string? SwatchHex = null, IReadOnlyList<MenuEntry>? Children = null)
{
    public static MenuEntry Separator { get; } = new(0, string.Empty);
    public static MenuEntry Label(string text, string glyph = "") => new(0, text, glyph, IsEnabled: false);
    public bool IsSeparator => Text.Length == 0;
}

/// <summary>
/// A right-click menu in the colors of the current theme. It is a normal Windows menu whose rows we draw ourselves
/// ("owner-drawn"), so the keyboard, screen readers and closing with a click elsewhere work as in every other app.
/// </summary>
public sealed unsafe class ThemedMenu : IDisposable
{
    private const string ClassName = "TabbedWindow.MenuOwner";
    private const uint WmDrawItem = 0x002B, WmMeasureItem = 0x002C, WmMenuChar = 0x0120, WmEnterIdle = 0x0121, WmNull = 0;
    private const uint TpmReturnCommand = 0x0100, TpmRightButton = 0x0002, TpmBottomAlign = 0x0020;
    private const uint WmKeyDown = 0x0100, VkDown = 0x28;
    private const int MenuCharExecute = 2; // MNC_EXECUTE
    private static bool s_classRegistered;
    private static ThemedMenu? s_open; // Windows shows only one menu at a time per thread.

    private readonly List<MenuEntry> _entries = [];
    private readonly Dictionary<nint, IReadOnlyList<MenuEntry>> _menus = [];
    private readonly HashSet<nint> _styledWindows = [];
    private readonly ThemedMenuPainter _painter;
    private readonly uint _borderColor;
    private readonly nint _owner, _background;
    private nint _root;

    private ThemedMenu(StripTheme theme, uint dpi, int x, int y)
    {
        EnsureClassRegistered();
        _painter = new ThemedMenuPainter(theme, dpi);
        _borderColor = StripTheme.ToColorRef(theme.PanelDivider);
        _background = CreateSolidBrush(StripTheme.ToColorRef(theme.PanelColor));
        _owner = CreateWindowExW(0x00000080u, ClassName, "Tabbed Window menu", 0x80000000u, x, y, 0, 0, 0, 0, GetModuleHandleW(null), 0); // WS_EX_TOOLWINDOW, WS_POPUP
    }

    /// <summary>
    /// Shows the menu and waits until it closes. Returns the chosen id, or 0. A menu needs the keyboard focus, so
    /// afterwards the focus goes to <paramref name="returnFocusTo"/>, unless the user already clicked another window.
    /// While one menu is open, a request for another one returns 0 at once.
    /// </summary>
    public static int Show(StripVisualOptions options, IReadOnlyList<MenuEntry> entries, int x, int y, nint returnFocusTo, bool openUpward = false, RgbColor? titleBarColor = null, bool matchesStrip = false)
    {
        if (s_open is not null) { return 0; }
        StripTheme theme = new() { MatchesStrip = matchesStrip, TitleBarColor = titleBarColor };
        theme.Apply(options);
        using ThemedMenu menu = new(theme, GetDpiAt(x, y), x, y);
        s_open = menu;
        try { return menu.Track(menu._root = menu.Build(entries), x, y, returnFocusTo, openUpward); }
        finally { s_open = null; }
    }

    public void Dispose()
    {
        if (_root != 0) { _ = DestroyMenu(_root); } // This also destroys its submenus.
        _ = DestroyWindow(_owner);
        _ = DeleteObject(_background);
        _painter.Dispose();
    }

    private int Track(nint menu, int x, int y, nint returnFocusTo, bool openUpward)
    {
        _ = SetForegroundWindow(_owner); // Without this, a click elsewhere would not close the menu.
        uint command = TrackPopupMenuEx(menu, TpmReturnCommand | TpmRightButton | (openUpward ? TpmBottomAlign : 0), x, y, _owner, 0);
        _ = PostMessageW(_owner, WmNull, 0, 0); // Windows documents this step for menus of tray icons.
        if (returnFocusTo != 0 && GetForegroundWindow() == _owner) { _ = SetForegroundWindow(returnFocusTo); }
        return (int)command;
    }

    private nint Build(IReadOnlyList<MenuEntry> entries)
    {
        nint menu = CreatePopupMenu();
        MenuInfo info = new() { Size = (uint)sizeof(MenuInfo), Mask = 0x02, Background = _background }; // MIM_BACKGROUND
        _ = SetMenuInfo(menu, &info);
        for (int i = 0; i < entries.Count; i++)
        {
            MenuEntry entry = entries[i];
            nint children = entry.Children is { } list ? Build(list) : 0;
            _entries.Add(entry);
            // The row also gets its text, although we draw it: screen readers read it from there.
            // Windows makes the letter after a single "&" a shortcut key. "&&" stands for a normal "&".
            fixed (char* text = entry.Text.Replace("&", "&&", StringComparison.Ordinal))
            {
                MenuItemInfo item = new()
                {
                    Size = (uint)sizeof(MenuItemInfo),
                    Mask = 0x0001 | 0x0002 | 0x0004 | 0x0020 | 0x0040 | 0x0100, // state, id, submenu, data, string, type
                    Type = 0x0100u | (entry.IsSeparator ? 0x0800u : 0u), // MFT_OWNERDRAW, MFT_SEPARATOR
                    State = (entry.IsEnabled ? 0u : 0x0003u) | (entry.IsChecked ? 0x0008u : 0u), // MFS_DISABLED, MFS_CHECKED
                    Id = (uint)entry.Id,
                    SubMenu = children,
                    ItemData = (nuint)(_entries.Count - 1),
                    Text = text
                };
                _ = InsertMenuItemW(menu, (uint)i, true, &item);
            }
        }

        _menus[menu] = entries;
        return menu;
    }

    // While a menu waits for input, Windows sends WM_ENTERIDLE many times per second with the handle of the menu window.
    // One pass per window is enough.
    // Without this step, a menu with its own drawing has the square corners and the grey frame of old Windows versions.
    private void StyleMenuWindow(nint menuWindow)
    {
        if (!_styledWindows.Add(menuWindow)) { return; }
        int round = 2; // DWMWCP_ROUND
        _ = DwmSetWindowAttribute(menuWindow, 33, &round, sizeof(int));
        uint border = _borderColor;
        _ = DwmSetWindowAttribute(menuWindow, 34, &border, sizeof(uint)); // DWMWA_BORDER_COLOR
    }

    // Windows finds the letters of a menu by itself only when it also draws the menu.
    // A letter that one row has runs that row. A letter that several rows share only moves the selection to the next one.
    private nint HandleMenuChar(char typed, nint menu)
    {
        IReadOnlyList<MenuEntry> entries = _menus[menu];
        List<int> matches = [.. Enumerable.Range(0, entries.Count).Where(i => entries[i] is { IsEnabled: true, IsSeparator: false } entry && char.ToUpperInvariant(entry.Text[0]) == char.ToUpperInvariant(typed))];
        if (matches.Count == 0) { return 0; }
        if (matches.Count == 1) { return (MenuCharExecute << 16) | matches[0]; }

        int current = Enumerable.Range(0, entries.Count).FirstOrDefault(i => (GetMenuState(menu, (uint)i, 0x0400) & 0x0080) != 0, -1); // MF_BYPOSITION, MF_HILITE
        int target = matches.Find(i => i > current) is var next && next > current ? next : matches[0];
        // Windows documents an answer that means "select, but do not run" (MNC_SELECT), but in our tests it ran the row too. The Down key does that, and it skips only separators.
        for (int i = current; i != target;)
        {
            i = (i + 1) % entries.Count;
            if (!entries[i].IsSeparator) { _ = PostMessageW(_owner, WmKeyDown, VkDown, 0); }
        }

        return 0;
    }

    private static uint GetDpiAt(int x, int y) =>
        GetDpiForMonitor(MonitorFromPoint(new NativePoint { X = x, Y = y }, 2), 0, out uint dpi, out _) == 0 ? dpi : DpiScale.BaselineDpi;

    private static void EnsureClassRegistered()
    {
        if (s_classRegistered) { return; }
        fixed (char* name = ClassName)
        {
            WndClassExW cls = new() { Size = (uint)sizeof(WndClassExW), WndProc = &WndProc, Instance = GetModuleHandleW(null), ClassName = name };
            if (RegisterClassExW(&cls) == 0) { throw new InvalidOperationException("Failed to register the menu window class."); }
        }

        s_classRegistered = true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        // An error that leaves this function would end the app at once, without giving the tabs their windows back.
        try { return s_open?.HandleMessage(msg, wParam, lParam) ?? DefWindowProcW(hwnd, msg, wParam, lParam); }
        catch { return DefWindowProcW(hwnd, msg, wParam, lParam); }
    }

    private nint? HandleMessage(uint msg, nuint wParam, nint lParam)
    {
        switch (msg)
        {
            case WmMeasureItem: MeasureItem* size = (MeasureItem*)lParam; _painter.Measure(size, _entries[(int)size->ItemData]); return 1;
            case WmDrawItem: DrawItem* draw = (DrawItem*)lParam; _painter.Paint(draw, _entries[(int)draw->ItemData]); return 1;
            case WmEnterIdle: StyleMenuWindow(lParam); return 0;
            case WmMenuChar: return HandleMenuChar((char)(wParam & 0xFFFF), lParam);
            default: return null;
        }
    }
}
