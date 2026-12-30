using static TabbedWindow.Strip.SearchablePickerNative;

namespace TabbedWindow.Strip;

/// <summary>Drawing steps that the search popup and the menus share. They use GDI, the classic Windows drawing system.</summary>
internal static unsafe class PopupDrawing
{
    public const string TextFace = "Segoe UI Variable Text", GlyphFace = "Segoe Fluent Icons";
    public const uint AlignRight = 0x0002, AlignCenter = 0x0001;
    // DT_SINGLELINE | DT_VCENTER | DT_NOPREFIX | DT_END_ELLIPSIS
    private const uint TextFlags = 0x8824;
    private const int StockNullPen = 8;

    // Quality 5 is ClearType, which keeps small text sharp.
    public static nint Font(int heightPx, int weight, string face) =>
        CreateFontW(-heightPx, 0, 0, 0, weight, 0, 0, 0, 1, 0, 0, 5, 0, face);

    public static void Text(nint hdc, string text, nint font, Windows.UI.Color color, int left, int top, int right, int bottom, uint align)
    {
        nint old = SelectObject(hdc, font);
        _ = SetTextColor(hdc, StripTheme.ToColorRef(color));
        NativeRect rect = new() { Left = left, Top = top, Right = right, Bottom = bottom };
        _ = DrawTextW(hdc, text, text.Length, &rect, TextFlags | align);
        _ = SelectObject(hdc, old);
    }

    public static int MeasureWidth(nint hdc, string text, nint font)
    {
        nint old = SelectObject(hdc, font);
        NativeRect rect = default;
        _ = DrawTextW(hdc, text, text.Length, &rect, 0x0C20); // DT_CALCRECT | DT_SINGLELINE | DT_NOPREFIX
        _ = SelectObject(hdc, old);
        return rect.Right - rect.Left;
    }

    public static void FillRounded(nint hdc, int left, int top, int right, int bottom, int diameter, Windows.UI.Color color)
    {
        nint brush = CreateSolidBrush(StripTheme.ToColorRef(color));
        nint oldBrush = SelectObject(hdc, brush);
        nint oldPen = SelectObject(hdc, GetStockObject(StockNullPen));
        _ = RoundRect(hdc, left, top, right + 1, bottom + 1, diameter, diameter);
        _ = SelectObject(hdc, oldPen);
        _ = SelectObject(hdc, oldBrush);
        _ = DeleteObject(brush);
    }

    public static void Delete(params ReadOnlySpan<nint> fonts)
    {
        foreach (nint font in fonts)
        {
            if (font != 0) { _ = DeleteObject(font); }
        }
    }
}
