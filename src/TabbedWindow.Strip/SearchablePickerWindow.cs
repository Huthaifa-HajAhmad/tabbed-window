using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TabbedWindow.Core;
using static TabbedWindow.Strip.SearchablePickerNative;

namespace TabbedWindow.Strip;

/// <summary>
/// Search popup used by the command palette, "Group with…" and the list of hidden tabs.
/// It uses a standard Windows text box and list box, so screen readers and keyboard
/// navigation work, and draws its own rows through <see cref="PickerPainter"/>.
/// </summary>
public sealed unsafe class SearchablePickerWindow : IDisposable
{
    private const string ClassName = "TabbedWindow.SearchPicker";
    private const uint WmCommand = 0x0111, WmActivate = 0x0006, WmKeyDown = 0x0100, WmDestroy = 0x0002, WmSetFont = 0x0030;
    private const uint EnChange = 0x0300;
    private const int VkTab = 0x09, VkEscape = 0x1B, VkReturn = 0x0D, VkEnd = 0x23, VkHome = 0x24, VkUp = 0x26, VkDown = 0x28;
    private const int WaInactive = 0, EditId = 101;
    private const int WidthDip = 480, MaxListDip = 420, EdgeDip = 6, EditHeightDip = 22, CenteredTopDip = 64;

    private static readonly Dictionary<nint, SearchablePickerWindow> s_instances = [];
    private static bool s_classRegistered;

    private readonly PopupColors _colors = new();
    private readonly PickerPainter _painter;
    private nint _hwnd, _editHwnd, _placeholderHwnd;
    private PickerListBox? _list;
    private uint _dpi = DpiScale.BaselineDpi;
    private IReadOnlyList<PickerItem> _allItems = [];
    private string _emptyText = string.Empty;
    private Func<PickerItem, bool>? _onSelected;
    private Func<nint, bool>? _canRestoreForeground;
    private nint _priorForeground;
    private bool _closing, _disposed;

    public SearchablePickerWindow() => _painter = new PickerPainter(_colors.Theme);

    public bool IsOpen => _hwnd != 0 && IsWindowVisible(_hwnd);
    public nint Hwnd => _hwnd;
    public int FilteredCount => _list?.Count ?? 0;

    public void ApplyVisualOptions(StripVisualOptions options) => _colors.SetOptions(options);

    /// <summary>
    /// Opens below the anchor and lines up with its right edge. When centered, opens near the
    /// top middle of the anchor, which is normally the active window.
    /// </summary>
    public void Show(
        PixelRect anchorRect,
        uint dpi,
        string placeholder,
        IReadOnlyList<PickerItem> items,
        nint priorForegroundHwnd,
        Func<nint, bool> canRestoreForeground,
        Func<PickerItem, bool> onSelected,
        bool centered = false,
        string emptyText = "No matches")
    {
        if (_disposed) { return; }
        Hide(restoreFocus: false);
        _dpi = dpi == 0 ? DpiScale.BaselineDpi : dpi;
        PickerListBox list = EnsureCreated();
        _painter.SetDpi(_dpi, font =>
        {
            _ = SendMessageW(_editHwnd, WmSetFont, (nuint)font, 1);
            _ = SendMessageW(_placeholderHwnd, WmSetFont, (nuint)font, 1);
        });
        _colors.ApplyTo(_hwnd);

        _allItems = items;
        _emptyText = emptyText;
        _onSelected = onSelected;
        _priorForeground = priorForegroundHwnd;
        _canRestoreForeground = canRestoreForeground;
        list.RememberMouse();

        _ = SetWindowTextW(_editHwnd, string.Empty);
        _ = SetWindowTextW(_placeholderHwnd, placeholder);
        ApplyFilter(string.Empty);
        MoveNear(anchorRect, centered);

        _ = ShowWindow(_hwnd, 5); // SW_SHOW
        _ = SetForegroundWindow(_hwnd);
        _ = SetFocus(_editHwnd);
    }

    /// <summary>Redraws the rows, for example after an app icon has finished loading.</summary>
    public void RefreshRows()
    {
        if (IsOpen) { _list?.Redraw(); }
    }

    public bool PreTranslateKey(uint message, nuint wParam)
    {
        if (!IsOpen || message != WmKeyDown || _list is not { } list) { return false; }
        bool listHasFocus = GetFocus() == list.Hwnd;
        switch ((int)wParam)
        {
            case VkEscape: Hide(restoreFocus: true); return true;
            case VkReturn: CommitSelection(); return true;
            case VkTab: _ = SetFocus(listHasFocus ? _editHwnd : list.Hwnd); return true;
            case VkDown: list.MoveSelection(1); return true;
            case VkUp: list.MoveSelection(-1); return true;
            case VkHome when listHasFocus: list.Select(0); return true;
            case VkEnd when listHasFocus: list.Select(list.Count - 1); return true;
            default: return false;
        }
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
        bool stillOwnsFocus = GetForegroundWindow() is nint fg && (fg == _hwnd || fg == _editHwnd || fg == _list?.Hwnd);
        _ = ShowWindow(_hwnd, 0);
        if (restoreFocus && stillOwnsFocus) { RestoreForeground(_priorForeground, _canRestoreForeground); }
        _priorForeground = 0;
        _onSelected = null;
        _closing = false;
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        Hide(restoreFocus: false);
        if (_hwnd != 0)
        {
            _list?.Dispose();
            s_instances.Remove(_hwnd);
            _ = DestroyWindow(_hwnd);
            _hwnd = 0;
        }

        _painter.Dispose();
        _colors.Dispose();
    }

    private static void RestoreForeground(nint hwnd, Func<nint, bool>? isStillSameWindow)
    {
        if (hwnd != 0 && (isStillSameWindow?.Invoke(hwnd) ?? false)) { _ = SetForegroundWindow(hwnd); }
    }

    private int Px(int dip) => DpiScale.DipToPixels(dip, _dpi);

    private int ListTop => Px(PickerPainter.SearchRowDip) + Px(EdgeDip);

    private int ListHeight()
    {
        int content = _list?.ContentHeight() ?? 0;
        return content == 0 ? Px(PickerPainter.RowDip + PickerPainter.SectionDip) : Math.Min(content, Px(MaxListDip));
    }

    private void MoveNear(PixelRect anchor, bool centered)
    {
        int width = Px(WidthDip), height = ListTop + ListHeight() + Px(EdgeDip);
        PixelRect work = GetAnchorWorkArea(anchor);
        int left = centered ? anchor.Left + ((anchor.Width - width) / 2) : anchor.Right - width;
        int top = centered ? anchor.Top + Px(CenteredTopDip) : anchor.Bottom + Px(4);
        left = Math.Clamp(left, work.Left, Math.Max(work.Left, work.Right - width));
        top = Math.Clamp(top, work.Top, Math.Max(work.Top, work.Bottom - height));
        _ = SetWindowPos(_hwnd, 0, left, top, width, height, 0x0004u);
    }

    private void SizeToContent()
    {
        int width = Px(WidthDip), listHeight = ListHeight();
        int editTop = (Px(PickerPainter.SearchRowDip) - Px(EditHeightDip)) / 2, editLeft = Px(PickerPainter.SearchTextLeftDip);
        _ = SetWindowPos(_hwnd, 0, 0, 0, width, ListTop + listHeight + Px(EdgeDip), 0x0006u); // SWP_NOMOVE | SWP_NOZORDER
        _ = SetWindowPos(_editHwnd, 0, editLeft, editTop, width - editLeft - Px(12), Px(EditHeightDip), 0x0004u);
        // The scroll bar lies outside the popup, where Windows cuts it off. The wheel and the arrow keys still scroll.
        int hiddenBar = _list!.ContentHeight() > listHeight ? GetSystemMetricsForDpi(2, _dpi) : 0; // SM_CXVSCROLL
        bool isEmpty = GetWindowTextLengthW(_editHwnd) == 0;
        int afterCaret = Px(3), labelWidth = isEmpty ? width - editLeft - Px(16) : 1, labelHeight = isEmpty ? Px(EditHeightDip) : 1;
        _ = SetWindowPos(_placeholderHwnd, 0, editLeft + afterCaret, editTop, labelWidth, labelHeight, 0x0004u);
        _ = SetWindowPos(_list.Hwnd, 0, 0, ListTop, width + hiddenBar, _list.Count == 0 ? 0 : listHeight, 0x0004u);
    }

    private PickerListBox EnsureCreated()
    {
        if (_list is not null) { return _list; }
        EnsureClassRegistered();
        nint inst = GetModuleHandleW(null);
        // WS_POPUP | WS_CLIPCHILDREN. WS_EX_TOOLWINDOW keeps the popup out of the taskbar and Alt+Tab.
        _hwnd = CreateWindowExW(0x00000080u, ClassName, "Tabbed Window search", 0x82000000u, 0, 0, 480, 290, 0, 0, inst, 0);
        if (_hwnd == 0) { throw new InvalidOperationException("Failed to create the search popup."); }
        s_instances[_hwnd] = this;
        // Windows uses the label before a control as its name in screen readers. The first label lies on the
        // empty search box as its placeholder, because the built-in placeholder is too dark in dark mode.
        // The second one is one pixel in size because sighted users already see the section names.
        _placeholderHwnd = CreateWindowExW(0, "STATIC", string.Empty, 0x5400C080u, 0, 0, 1, 1, _hwnd, 0, inst, 0); // SS_NOPREFIX | SS_ENDELLIPSIS
        _editHwnd = CreateWindowExW(0, "EDIT", string.Empty, 0x54010080u, 0, 0, 10, 10, _hwnd, EditId, inst, 0);
        _ = CreateWindowExW(0, "STATIC", "Results", 0x50000000u, 0, 0, 1, 1, _hwnd, 0, inst, 0);
        _list = new PickerListBox(_hwnd, _painter, CommitSelection);
        return _list;
    }

    private void ApplyFilter(string query)
    {
        string trimmed = query.Trim();
        _list?.SetItems([.. _allItems.Where(i => trimmed.Length == 0
            || i.Title.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
            || i.Subtitle.Contains(trimmed, StringComparison.OrdinalIgnoreCase))]);

        SizeToContent();
        _ = InvalidateRect(_hwnd, null, true);
    }

    private void CommitSelection()
    {
        if (_list?.Selected is not { } chosen) { Hide(restoreFocus: true); return; }
        Func<PickerItem, bool>? callback = _onSelected;
        nint previous = _priorForeground;
        Func<nint, bool>? canRestore = _canRestoreForeground;
        Hide(restoreFocus: false);
        if (!(callback?.Invoke(chosen) ?? false)) { RestoreForeground(previous, canRestore); }
    }

    private string ReadEditText()
    {
        int len = GetWindowTextLengthW(_editHwnd);
        if (len <= 0) { return string.Empty; }
        char[] buf = new char[len + 1];
        fixed (char* p = buf) { return new string(p, 0, GetWindowTextW(_editHwnd, p, buf.Length)); }
    }

    private nint HandleMessage(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        if (_colors.TryHandleMessage(hwnd, msg, wParam, out nint colorResult))
        {
            if (msg == PopupColors.WmEraseBackground) { PaintBackground((nint)wParam); }
            return colorResult;
        }

        switch (msg)
        {
            case WmCommand when (int)(wParam & 0xFFFF) == EditId && (uint)((wParam >> 16) & 0xFFFF) == EnChange:
                ApplyFilter(ReadEditText());
                return 0;
            case PickerListBox.WmMeasureItem or PickerListBox.WmDrawItem:
                _list?.HandleParentMessage(msg, lParam);
                return 1;
            case WmActivate when (int)(wParam & 0xFFFF) == WaInactive && !_closing:
                Hide(restoreFocus: false);
                return 0;
            default:
                return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    private void PaintBackground(nint hdc)
    {
        _painter.PaintSearchRow(hdc, Px(WidthDip));
        if (_list?.Count == 0) { _painter.PaintEmptyText(hdc, _emptyText, Px(WidthDip)); }
    }

    private static void EnsureClassRegistered()
    {
        if (s_classRegistered) { return; }
        fixed (char* name = ClassName)
        {
            WndClassExW cls = new() { Size = (uint)sizeof(WndClassExW), WndProc = &WndProc, Instance = GetModuleHandleW(null), Cursor = LoadCursorW(0, 32512), ClassName = name };
            if (RegisterClassExW(&cls) == 0) { throw new InvalidOperationException("Failed to register the search popup class."); }
        }
        s_classRegistered = true;
    }

    // An exception must never cross from .NET into Windows, so failures use the default handling.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        try
        {
            if (msg == WmDestroy) { s_instances.Remove(hwnd); return 0; }
            return s_instances.TryGetValue(hwnd, out SearchablePickerWindow? self) ? self.HandleMessage(hwnd, msg, wParam, lParam) : DefWindowProcW(hwnd, msg, wParam, lParam);
        }
        catch { return DefWindowProcW(hwnd, msg, wParam, lParam); }
    }
}
