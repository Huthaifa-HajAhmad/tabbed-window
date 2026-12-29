using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindowsTabber.Core;

namespace WindowsTabber.Strip;

public sealed record PickerItem(string Id, string Title, string Subtitle, bool IsHighlighted = false);

/// <summary>
/// Shared lightweight activating searchable popup window used by both the Overflow picker
/// and "Group with..." hotkey picker. Uses native EDIT and LISTBOX controls on the UI thread
/// with WS_EX_TOOLWINDOW (keeps the popup off the taskbar and Alt+Tab).
/// </summary>
public sealed unsafe class SearchablePickerWindow : IDisposable
{
    private const string ClassName = "WindowsTabber.SearchPicker";
    private const uint WmCommand = 0x0111, WmActivate = 0x0006, WmKeyDown = 0x0100, WmDestroy = 0x0002, WmSetFont = 0x0030;
    private const uint EnChange = 0x0300, LbnDblClk = 2, LbResetContent = 0x0184, LbAddString = 0x0180;
    private const uint LbGetCurSel = 0x0188, LbSetCurSel = 0x0186, LbGetCount = 0x018B;
    private const int VkEscape = 0x1B, VkReturn = 0x0D, VkUp = 0x26, VkDown = 0x28;
    private const int WaInactive = 0, EditId = 101, ListId = 102;
    private const int PickerWidthDip = 360, SearchHeightDip = 34, RowHeightDip = 32, MaxRows = 8, PadDip = 8;

    private static readonly Dictionary<nint, SearchablePickerWindow> s_instances = [];
    private static bool s_classRegistered;

    private nint _hwnd, _editHwnd, _listHwnd, _font;
    private uint _cachedDpi;
    private IReadOnlyList<PickerItem> _allItems = [];
    private List<PickerItem> _filtered = [];
    private Func<PickerItem, bool>? _onSelected;
    private Func<nint, bool>? _canRestoreForeground;
    private nint _priorForeground;
    private bool _closing;
    private bool _disposed;

    public bool IsOpen => _hwnd != 0 && IsWindowVisible(_hwnd);
    public nint Hwnd => _hwnd;
    public int FilteredCount => _filtered.Count;

    public void Show(
        PixelRect anchorRect,
        uint dpi,
        string placeholder,
        IReadOnlyList<PickerItem> items,
        nint priorForegroundHwnd,
        Func<nint, bool> canRestoreForeground,
        Func<PickerItem, bool> onSelected)
    {
        if (_disposed) { return; }
        Hide(restoreFocus: false);
        uint safeDpi = dpi == 0 ? DpiScale.BaselineDpi : dpi;
        EnsureCreated(safeDpi);

        _allItems = items;
        _onSelected = onSelected;
        _priorForeground = priorForegroundHwnd;
        _canRestoreForeground = canRestoreForeground;

        int rows = Math.Clamp(items.Count, 1, MaxRows);
        int width = DpiScale.DipToPixels(PickerWidthDip, safeDpi);
        int pad = DpiScale.DipToPixels(PadDip, safeDpi);
        int editH = DpiScale.DipToPixels(SearchHeightDip, safeDpi);
        int listH = DpiScale.DipToPixels(rows * RowHeightDip, safeDpi);
        int totalH = (pad * 3) + editH + listH;

        PixelRect work = GetAnchorWorkArea(anchorRect);
        int maxX = Math.Max(work.Left, work.Right - width);
        int maxY = Math.Max(work.Top, work.Bottom - totalH);
        int x = Math.Clamp(anchorRect.Right - width, work.Left, maxX);
        int y = Math.Clamp(anchorRect.Bottom + DpiScale.DipToPixels(4, safeDpi), work.Top, maxY);
        _ = SetWindowPos(_hwnd, 0, x, y, width, totalH, 0x0004u); // SWP_NOZORDER
        _ = SetWindowPos(_editHwnd, 0, pad, pad, width - (pad * 2), editH, 0x0004u);
        _ = SetWindowPos(_listHwnd, 0, pad, (pad * 2) + editH, width - (pad * 2), listH, 0x0004u);

        _ = SetWindowTextW(_editHwnd, string.Empty);
        _ = SendMessageW(_editHwnd, 0x1501, 1, placeholder); // EM_SETCUEBANNER
        ApplyFilter(string.Empty);

        _ = ShowWindow(_hwnd, 5); // SW_SHOW
        _ = SetForegroundWindow(_hwnd);
        _ = SetFocus(_editHwnd);
    }

    public bool PreTranslateKey(uint message, nuint wParam)
    {
        if (!IsOpen || message != WmKeyDown) { return false; }
        int vk = (int)wParam;
        if (vk == VkEscape) { Hide(restoreFocus: true); return true; }
        if (vk == VkReturn) { CommitSelection(); return true; }
        if (vk == VkDown) { MoveSelection(1); return true; }
        if (vk == VkUp) { MoveSelection(-1); return true; }
        return false;
    }

    public void FilterTextForTest(string query)
    {
        if (_editHwnd != 0) { _ = SetWindowTextW(_editHwnd, query); }
        ApplyFilter(query);
    }

    public void Hide(bool restoreFocus)
    {
        if (_closing || _hwnd == 0) { return; }
        _closing = true;
        try
        {
            bool stillOwnsFocus = GetForegroundWindow() is nint fg && (fg == _hwnd || fg == _editHwnd || fg == _listHwnd);
            _ = ShowWindow(_hwnd, 0); // SW_HIDE
            if (restoreFocus && stillOwnsFocus && _priorForeground != 0 && (_canRestoreForeground?.Invoke(_priorForeground) ?? false))
            {
                _ = SetForegroundWindow(_priorForeground);
            }

            _priorForeground = 0;
            _onSelected = null;
        }
        finally
        {
            _closing = false;
        }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        Hide(restoreFocus: false);
        if (_hwnd != 0) { s_instances.Remove(_hwnd); _ = DestroyWindow(_hwnd); _hwnd = 0; }
        if (_font != 0) { _ = DeleteObject(_font); _font = 0; }
    }

    private void EnsureCreated(uint dpi)
    {
        if (_hwnd == 0)
        {
            EnsureClassRegistered();
            nint inst = GetModuleHandleW(null);
            // WS_POPUP | WS_BORDER | WS_CLIPCHILDREN with WS_EX_TOOLWINDOW so picker stays off taskbar/Alt+Tab.
            _hwnd = CreateWindowExW(0x00000080u, ClassName, "Windows Tabber Picker", 0x82800000u, 0, 0, 360, 260, 0, 0, inst, 0);
            if (_hwnd == 0) { throw new InvalidOperationException("Failed to create searchable picker window."); }
            s_instances[_hwnd] = this;
            _editHwnd = CreateWindowExW(0x00000200u, "EDIT", string.Empty, 0x50000080u, 8, 8, 344, 34, _hwnd, (nint)EditId, inst, 0);
            _listHwnd = CreateWindowExW(0x00000200u, "LISTBOX", string.Empty, 0x50200101u, 8, 50, 344, 200, _hwnd, (nint)ListId, inst, 0);
        }

        if (_cachedDpi != dpi)
        {
            if (_font != 0) { _ = DeleteObject(_font); _font = 0; }
            int fontH = -DpiScale.DipToPixels(13, dpi);
            _font = CreateFontW(fontH, 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI Variable Text");
            if (_font != 0)
            {
                _ = SendMessageW(_editHwnd, WmSetFont, (nuint)_font, 1);
                _ = SendMessageW(_listHwnd, WmSetFont, (nuint)_font, 1);
            }
            _cachedDpi = dpi;
        }
    }

    private static PixelRect GetAnchorWorkArea(PixelRect anchorRect)
    {
        NativeRect r = new() { Left = anchorRect.Left, Top = anchorRect.Top, Right = anchorRect.Right, Bottom = anchorRect.Bottom };
        nint monitor = MonitorFromRect(&r, 2); // MONITOR_DEFAULTTONEAREST
        MonitorInfo info = new() { Size = (uint)sizeof(MonitorInfo) };
        if (monitor != 0 && GetMonitorInfoW(monitor, &info))
        {
            return new PixelRect(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom);
        }

        return new PixelRect(0, 0, 1920, 1040);
    }

    private void ApplyFilter(string query)
    {
        string trimmed = query.Trim();
        _filtered = string.IsNullOrEmpty(trimmed)
            ? [.. _allItems]
            : [.. _allItems.Where(i => i.Title.Contains(trimmed, StringComparison.OrdinalIgnoreCase) || i.Subtitle.Contains(trimmed, StringComparison.OrdinalIgnoreCase))];

        _ = SendMessageW(_listHwnd, LbResetContent, 0, 0);
        for (int i = 0; i < _filtered.Count; i++)
        {
            PickerItem item = _filtered[i];
            string prefix = item.IsHighlighted ? "● " : "   ";
            string text = string.IsNullOrEmpty(item.Subtitle) ? $"{prefix}{item.Title}" : $"{prefix}{item.Title} — {item.Subtitle}";
            _ = SendMessageW(_listHwnd, LbAddString, 0, text);
        }

        if (_filtered.Count > 0) { _ = SendMessageW(_listHwnd, LbSetCurSel, 0, 0); }
    }

    private void MoveSelection(int delta)
    {
        int count = (int)SendMessageW(_listHwnd, LbGetCount, 0, 0);
        if (count <= 0) { return; }
        int cur = (int)SendMessageW(_listHwnd, LbGetCurSel, 0, 0);
        int next = Math.Clamp((cur < 0 ? 0 : cur) + delta, 0, count - 1);
        _ = SendMessageW(_listHwnd, LbSetCurSel, (nuint)next, 0);
    }

    private void CommitSelection()
    {
        int idx = (int)SendMessageW(_listHwnd, LbGetCurSel, 0, 0);
        if (idx < 0 || idx >= _filtered.Count) { Hide(restoreFocus: true); return; }
        PickerItem chosen = _filtered[idx];
        Func<PickerItem, bool>? callback = _onSelected;
        nint prevFg = _priorForeground;
        Func<nint, bool>? canRestore = _canRestoreForeground;
        Hide(restoreFocus: false);
        bool handled = callback?.Invoke(chosen) ?? false;
        if (!handled && prevFg != 0 && (canRestore?.Invoke(prevFg) ?? false))
        {
            _ = SetForegroundWindow(prevFg);
        }
    }

    private string ReadEditText()
    {
        int len = GetWindowTextLengthW(_editHwnd);
        if (len <= 0) { return string.Empty; }
        char[] buf = new char[len + 1];
        fixed (char* p = buf)
        {
            int copied = GetWindowTextW(_editHwnd, p, buf.Length);
            return copied > 0 ? new string(p, 0, copied) : string.Empty;
        }
    }

    private static void EnsureClassRegistered()
    {
        if (s_classRegistered) { return; }
        fixed (char* name = ClassName)
        {
            WndClassExW cls = new() { Size = (uint)sizeof(WndClassExW), WndProc = &WndProc, Instance = GetModuleHandleW(null), Background = 6, ClassName = name };
            if (RegisterClassExW(&cls) == 0) { throw new InvalidOperationException("Failed to register searchable picker class."); }
        }
        s_classRegistered = true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        try
        {
            if (!s_instances.TryGetValue(hwnd, out SearchablePickerWindow? self)) { return DefWindowProcW(hwnd, msg, wParam, lParam); }
            if (msg == WmCommand)
            {
                int ctrlId = (int)(wParam & 0xFFFF);
                uint notify = (uint)((wParam >> 16) & 0xFFFF);
                if (ctrlId == EditId && notify == EnChange) { self.ApplyFilter(self.ReadEditText()); return 0; }
                if (ctrlId == ListId && notify == LbnDblClk) { self.CommitSelection(); return 0; }
            }
            else if (msg == WmActivate && (int)(wParam & 0xFFFF) == WaInactive && !self._closing)
            {
                self.Hide(restoreFocus: false);
                return 0;
            }
            else if (msg == WmDestroy)
            {
                s_instances.Remove(hwnd);
                return 0;
            }
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
        catch { return DefWindowProcW(hwnd, msg, wParam, lParam); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public uint Size; public NativeRect Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct WndClassExW { public uint Size, Style; public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> WndProc; public int ClsExtra, WndExtra; public nint Instance, Icon, Cursor, Background; public char* MenuName, ClassName; public nint SmallIcon; }
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern nint GetModuleHandleW(char* name);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint MonitorFromRect(NativeRect* rect, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetMonitorInfoW(nint monitor, MonitorInfo* info);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern ushort RegisterClassExW(WndClassExW* cls);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool ShowWindow(nint hwnd, int cmd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SetFocus(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint DefWindowProcW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern bool SetWindowTextW(nint hwnd, string text);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetWindowTextLengthW(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetWindowTextW(nint hwnd, char* buf, int count);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SendMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern nint SendMessageW(nint hwnd, uint msg, nuint wParam, string lParam);
    [DllImport("gdi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern nint CreateFontW(int h, int w, int esc, int ori, int weight, uint italic, uint under, uint strike, uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, string face);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern bool DeleteObject(nint obj);
}
