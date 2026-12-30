using TabbedWindow.Core;
using static TabbedWindow.Strip.SearchablePickerNative;

namespace TabbedWindow.Strip;

/// <summary>
/// Applies the current theme to the search and rename popups, which contain standard Windows
/// text boxes. Windows asks the parent window for their colors through WM_CTLCOLOR messages.
/// </summary>
internal sealed unsafe class PopupColors : IDisposable
{
    public const uint WmEraseBackground = 0x0014;
    private const uint WmColorEdit = 0x0133, WmColorListBox = 0x0134, WmColorStatic = 0x0138;
    private nint _panelBrush;

    public StripTheme Theme { get; } = new();

    public void SetOptions(StripVisualOptions options) => Theme.Apply(options);

    public void ApplyTo(nint hwnd)
    {
        Theme.Refresh();
        if (_panelBrush != 0) { _ = DeleteObject(_panelBrush); }
        _panelBrush = CreateSolidBrush(StripTheme.ToColorRef(Theme.PanelColor));

        int dark = !Theme.IsHighContrast && !Theme.IsLight ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, 20, &dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
        int round = 2; // DWMWCP_ROUND
        _ = DwmSetWindowAttribute(hwnd, 33, &round, sizeof(int));
        uint border = Theme.BorderColorRef;
        _ = DwmSetWindowAttribute(hwnd, 34, &border, sizeof(uint)); // DWMWA_BORDER_COLOR
    }

    public bool TryHandleMessage(nint hwnd, uint msg, nuint wParam, out nint result)
    {
        result = 0;
        if (_panelBrush == 0) { return false; }
        if (msg == WmEraseBackground && GetClientRect(hwnd, out NativeRect client))
        {
            _ = FillRect((nint)wParam, &client, _panelBrush);
            result = 1;
            return true;
        }

        if (msg is not (WmColorEdit or WmColorListBox or WmColorStatic)) { return false; }
        _ = SetTextColor((nint)wParam, StripTheme.ToColorRef(msg == WmColorStatic ? Theme.PanelHintText : Theme.PanelText));
        _ = SetBkColor((nint)wParam, StripTheme.ToColorRef(Theme.PanelColor));
        result = _panelBrush;
        return true;
    }

    public static void Fill(nint hdc, int left, int top, int right, int bottom, Windows.UI.Color color)
    {
        NativeRect rect = new() { Left = left, Top = top, Right = right, Bottom = bottom };
        nint brush = CreateSolidBrush(StripTheme.ToColorRef(color));
        _ = FillRect(hdc, &rect, brush);
        _ = DeleteObject(brush);
    }

    public void Dispose()
    {
        if (_panelBrush != 0) { _ = DeleteObject(_panelBrush); _panelBrush = 0; }
    }
}
