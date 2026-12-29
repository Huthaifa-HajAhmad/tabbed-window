using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindowsTabber.Core;
using static WindowsTabber.Strip.SearchablePickerNative;

namespace WindowsTabber.Strip;

public sealed record PickerItem(string Id, string Title, string Subtitle, bool IsHighlighted = false);

/// <summary>
/// Shared lightweight activating searchable popup window used by Overflow, "Group with...",
/// and the Command Palette. Includes accessible labels for screen readers (Narrator/UIA),
/// Tab/Home/End/Arrow keyboard navigation, and High Contrast / dark-mode chrome parity.
/// </summary>
public sealed unsafe class SearchablePickerWindow : IDisposable
{
    private const string ClassName = "WindowsTabber.SearchPicker";
    private const uint WmCommand = 0x0111, WmActivate = 0x0006, WmKeyDown = 0x0100, WmDestroy = 0x0002, WmSetFont = 0x0030;
    private const uint EnChange = 0x0300, LbnDblClk = 2, LbResetContent = 0x0184, LbAddString = 0x0180;
    private const uint LbGetCurSel = 0x0188, LbSetCurSel = 0x0186, LbGetCount = 0x018B;
    private const int VkTab = 0x09, VkEscape = 0x1B, VkReturn = 0x0D, VkEnd = 0x23, VkHome = 0x24, VkUp = 0x26, VkDown = 0x28;
    private const int WaInactive = 0, EditId = 101, ListId = 102;
    private const int PickerWidthDip = 360, LabelHeightDip = 18, SearchHeightDip = 32, RowHeightDip = 32, MaxRows = 8, PadDip = 8;

    private static readonly Dictionary<nint, SearchablePickerWindow> s_instances = [];
    private static bool s_classRegistered;

    private readonly StripTheme _theme = new();
    private readonly nint _darkBrush = CreateSolidBrush(DarkBgColorRef);
    private nint _hwnd, _filterLabelHwnd, _editHwnd, _resultsLabelHwnd, _listHwnd, _font;
    private uint _cachedDpi;
    private IReadOnlyList<PickerItem> _allItems = [];
    private List<PickerItem> _filtered = [];
    private Func<PickerItem, bool>? _onSelected;
    private Func<nint, bool>? _canRestoreForeground;
    private nint _priorForeground;
    private bool _closing, _disposed;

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
        _theme.Refresh();
        uint safeDpi = dpi == 0 ? DpiScale.BaselineDpi : dpi;
        EnsureCreated(safeDpi);
        ApplySystemChrome(_hwnd, _theme.IsLight, _theme.IsHighContrast);

        _allItems = items;
        _onSelected = onSelected;
        _priorForeground = priorForegroundHwnd;
        _canRestoreForeground = canRestoreForeground;

        LayoutControls(anchorRect, safeDpi, Math.Clamp(items.Count, 1, MaxRows));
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
        if (vk == VkTab) { ToggleControlFocus(); return true; }
        if (vk == VkDown) { MoveSelection(1); return true; }
        if (vk == VkUp) { MoveSelection(-1); return true; }
        if (GetFocus() == _listHwnd && (vk == VkHome || vk == VkEnd))
        {
            SelectBoundary(end: vk == VkEnd);
            return true;
        }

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
            _ = ShowWindow(_hwnd, 0);
            if (restoreFocus && stillOwnsFocus && _priorForeground != 0 && (_canRestoreForeground?.Invoke(_priorForeground) ?? false))
            {
                _ = SetForegroundWindow(_priorForeground);
            }

            _priorForeground = 0;
            _onSelected = null;
        }
        finally { _closing = false; }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        Hide(restoreFocus: false);
        if (_hwnd != 0) { s_instances.Remove(_hwnd); _ = DestroyWindow(_hwnd); _hwnd = 0; }
        if (_font != 0) { _ = DeleteObject(_font); _font = 0; }
        if (_darkBrush != 0) { _ = DeleteObject(_darkBrush); }
    }

    private void LayoutControls(PixelRect anchorRect, uint dpi, int rows)
    {
        int width = DpiScale.DipToPixels(PickerWidthDip, dpi);
        int pad = DpiScale.DipToPixels(PadDip, dpi);
        int lblH = DpiScale.DipToPixels(LabelHeightDip, dpi);
        int editH = DpiScale.DipToPixels(SearchHeightDip, dpi);
        int listH = DpiScale.DipToPixels(rows * RowHeightDip, dpi);
        int totalH = (pad * 4) + (lblH * 2) + editH + listH;

        PixelRect work = GetAnchorWorkArea(anchorRect);
        int x = Math.Clamp(anchorRect.Right - width, work.Left, Math.Max(work.Left, work.Right - width));
        int y = Math.Clamp(anchorRect.Bottom + DpiScale.DipToPixels(4, dpi), work.Top, Math.Max(work.Top, work.Bottom - totalH));
        int innerW = width - (pad * 2);

        _ = SetWindowPos(_hwnd, 0, x, y, width, totalH, 0x0004u);
        _ = SetWindowPos(_filterLabelHwnd, 0, pad, pad, innerW, lblH, 0x0004u);
        _ = SetWindowPos(_editHwnd, 0, pad, pad + lblH, innerW, editH, 0x0004u);
        _ = SetWindowPos(_resultsLabelHwnd, 0, pad, (pad * 2) + lblH + editH, innerW, lblH, 0x0004u);
        _ = SetWindowPos(_listHwnd, 0, pad, (pad * 2) + (lblH * 2) + editH, innerW, listH, 0x0004u);
    }

    private void EnsureCreated(uint dpi)
    {
        if (_hwnd == 0)
        {
            EnsureClassRegistered();
            nint inst = GetModuleHandleW(null);
            // WS_POPUP | WS_BORDER | WS_CLIPCHILDREN with WS_EX_TOOLWINDOW keeps the picker off taskbar/Alt+Tab.
            _hwnd = CreateWindowExW(0x00000080u, ClassName, "Windows Tabber Picker", 0x82800000u, 0, 0, 360, 290, 0, 0, inst, 0);
            if (_hwnd == 0) { throw new InvalidOperationException("Failed to create searchable picker window."); }
            s_instances[_hwnd] = this;
            // Preceding STATIC labels give Narrator/UIA explicit accessible names for the EDIT and LISTBOX controls.
            _filterLabelHwnd = CreateWindowExW(0, "STATIC", "&Filter", 0x50000000u, 8, 8, 344, 18, _hwnd, 0, inst, 0);
            _editHwnd = CreateWindowExW(0x00000200u, "EDIT", string.Empty, 0x50010080u, 8, 26, 344, 32, _hwnd, (nint)EditId, inst, 0);
            _resultsLabelHwnd = CreateWindowExW(0, "STATIC", "&Results", 0x50000000u, 8, 66, 344, 18, _hwnd, 0, inst, 0);
            _listHwnd = CreateWindowExW(0x00000200u, "LISTBOX", string.Empty, 0x50210101u, 8, 84, 344, 198, _hwnd, (nint)ListId, inst, 0);
        }

        if (_cachedDpi != dpi)
        {
            if (_font != 0) { _ = DeleteObject(_font); _font = 0; }
            _font = CreateFontW(-DpiScale.DipToPixels(13, dpi), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI Variable Text");
            if (_font != 0)
            {
                _ = SendMessageW(_filterLabelHwnd, WmSetFont, (nuint)_font, 1);
                _ = SendMessageW(_editHwnd, WmSetFont, (nuint)_font, 1);
                _ = SendMessageW(_resultsLabelHwnd, WmSetFont, (nuint)_font, 1);
                _ = SendMessageW(_listHwnd, WmSetFont, (nuint)_font, 1);
            }
            _cachedDpi = dpi;
        }
    }

    private void ToggleControlFocus() =>
        _ = SetFocus(GetFocus() == _listHwnd ? _editHwnd : _listHwnd);

    private void SelectBoundary(bool end)
    {
        int count = (int)SendMessageW(_listHwnd, LbGetCount, 0, 0);
        if (count > 0) { _ = SendMessageW(_listHwnd, LbSetCurSel, (nuint)(end ? count - 1 : 0), 0); }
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
            WndClassExW cls = new() { Size = (uint)sizeof(WndClassExW), WndProc = &WndProc, Instance = GetModuleHandleW(null), Background = (nint)(ColorWindow + 1), ClassName = name };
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
            if (TryHandleDarkModeColor(msg, wParam, hwnd, !self._theme.IsHighContrast && !self._theme.IsLight, self._darkBrush, out nint darkRes)) { return darkRes; }
            if (msg == WmCommand)
            {
                int ctrlId = (int)(wParam & 0xFFFF);
                uint notify = (uint)((wParam >> 16) & 0xFFFF);
                if (ctrlId == EditId && notify == EnChange) { self.ApplyFilter(self.ReadEditText()); return 0; }
                if (ctrlId == ListId && notify == LbnDblClk) { self.CommitSelection(); return 0; }
            }
            else if (msg == WmActivate && (int)(wParam & 0xFFFF) == WaInactive && !self._closing) { self.Hide(restoreFocus: false); return 0; }
            else if (msg == WmDestroy) { s_instances.Remove(hwnd); return 0; }
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
        catch { return DefWindowProcW(hwnd, msg, wParam, lParam); }
    }
}
