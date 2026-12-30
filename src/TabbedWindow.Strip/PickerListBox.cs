using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TabbedWindow.Core;
using static TabbedWindow.Strip.SearchablePickerNative;

namespace TabbedWindow.Strip;

/// <summary>
/// The result list inside <see cref="SearchablePickerWindow"/>: a standard Windows list box whose rows
/// are drawn by <see cref="PickerPainter"/>. The mouse selects the row under it, and one click chooses it.
/// </summary>
internal sealed unsafe class PickerListBox : IDisposable
{
    public const uint WmDrawItem = 0x002B, WmMeasureItem = 0x002C;
    private const uint WmMouseMove = 0x0200, WmLeftButtonUp = 0x0202;
    private const uint LbResetContent = 0x0184, LbAddString = 0x0180, LbGetCurSel = 0x0188, LbSetCurSel = 0x0186, LbItemFromPoint = 0x01A9;
    private const int GwlpWndProc = -4;

    private static readonly Dictionary<nint, PickerListBox> s_instances = [];

    private readonly PickerPainter _painter;
    private readonly Action _onClicked;
    private readonly nint _baseProc;
    private List<PickerItem> _items = [];
    private NativePoint _lastMouse;

    public nint Hwnd { get; }
    public int Count => _items.Count;
    public PickerItem? Selected => SelectedIndex is int i && i >= 0 && i < _items.Count ? _items[i] : null;

    public PickerListBox(nint parent, PickerPainter painter, Action onClicked)
    {
        _painter = painter;
        _onClicked = onClicked;
        // Child, visible, tab stop, scroll bar, LBS_NOTIFY, LBS_OWNERDRAWVARIABLE, LBS_HASSTRINGS, LBS_NOINTEGRALHEIGHT.
        Hwnd = CreateWindowExW(0, "LISTBOX", string.Empty, 0x50210161u, 0, 0, 10, 10, parent, 0, GetModuleHandleW(null), 0);
        if (Hwnd == 0) { throw new InvalidOperationException("Failed to create the search result list."); }
        s_instances[Hwnd] = this;
        _baseProc = SetWindowLongPtrW(Hwnd, GwlpWndProc, (nint)(delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint>)&ListProc);
    }

    public void SetItems(List<PickerItem> items)
    {
        _items = items;
        _ = SendMessageW(Hwnd, LbResetContent, 0, 0);
        foreach (PickerItem item in items)
        {
            // This text is not drawn. Screen readers read it as the name of the row.
            _ = SendMessageW(Hwnd, LbAddString, 0, item.Subtitle.Length == 0 ? item.Title : $"{item.Title}, {item.Subtitle}");
        }

        Select(0);
    }

    public int ContentHeight()
    {
        int height = 0;
        for (int i = 0; i < _items.Count; i++) { height += _painter.RowHeight(StartsSection(i)); }
        return height;
    }

    public void Select(int index)
    {
        if (index >= 0 && index < _items.Count && index != SelectedIndex) { _ = SendMessageW(Hwnd, LbSetCurSel, (nuint)index, 0); }
    }

    public void MoveSelection(int delta) => Select(Math.Clamp(SelectedIndex + delta, 0, Math.Max(0, _items.Count - 1)));

    /// <summary>
    /// Windows sends a mouse message when a list appears under a mouse that did not move.
    /// Remembering the position keeps that message from changing a keyboard user's selection.
    /// </summary>
    public void RememberMouse() => _ = GetCursorPos(out _lastMouse);

    public void Redraw() => _ = InvalidateRect(Hwnd, null, false);

    /// <summary>Windows sends the measure and draw requests for list rows to the parent window.</summary>
    public void HandleParentMessage(uint msg, nint lParam)
    {
        if (msg == WmMeasureItem)
        {
            MeasureItem* measure = (MeasureItem*)lParam;
            bool known = measure->ItemId < _items.Count;
            measure->ItemHeight = (uint)_painter.RowHeight(known && StartsSection((int)measure->ItemId));
            return;
        }

        DrawItem* draw = (DrawItem*)lParam;
        if (draw->ItemId < _items.Count) { _painter.PaintRow(draw, _items[(int)draw->ItemId], StartsSection((int)draw->ItemId)); }
    }

    // The parent window destroys the list box. Only the redirected message handler must be undone here.
    public void Dispose()
    {
        if (s_instances.Remove(Hwnd)) { _ = SetWindowLongPtrW(Hwnd, GwlpWndProc, _baseProc); }
    }

    private int SelectedIndex => (int)SendMessageW(Hwnd, LbGetCurSel, 0, 0);

    private bool StartsSection(int index) =>
        _items[index].Section.Length > 0 && (index == 0 || _items[index - 1].Section != _items[index].Section);

    private nint HandleMessage(uint msg, nuint wParam, nint lParam)
    {
        if (msg == WmMouseMove && GetCursorPos(out NativePoint mouse) && (mouse.X != _lastMouse.X || mouse.Y != _lastMouse.Y))
        {
            _lastMouse = mouse;
            Select(RowAt(lParam));
        }

        nint result = CallWindowProcW(_baseProc, Hwnd, msg, wParam, lParam);
        if (msg == WmLeftButtonUp && RowAt(lParam) >= 0) { _onClicked(); }
        return result;
    }

    private int RowAt(nint clientPoint)
    {
        nint hit = SendMessageW(Hwnd, LbItemFromPoint, 0, clientPoint);
        bool isOutside = ((hit >> 16) & 0xFFFF) != 0;
        return isOutside ? -1 : (int)(hit & 0xFFFF);
    }

    // An exception must never cross from .NET into Windows, so failures use the default handling.
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint ListProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        try { return s_instances.TryGetValue(hwnd, out PickerListBox? self) ? self.HandleMessage(msg, wParam, lParam) : DefWindowProcW(hwnd, msg, wParam, lParam); }
        catch { return DefWindowProcW(hwnd, msg, wParam, lParam); }
    }
}
