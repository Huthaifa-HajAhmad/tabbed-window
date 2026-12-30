using TabbedWindow.Core;
using static TabbedWindow.Strip.PopupDrawing;
using static TabbedWindow.Strip.SearchablePickerNative;

namespace TabbedWindow.Strip;

/// <summary>Measures and draws the rows of a <see cref="ThemedMenu"/>.</summary>
internal sealed unsafe class ThemedMenuPainter : IDisposable
{
    private const int RowDip = 32, SeparatorDip = 9, SideDip = 14, IconDip = 16, TextLeftDip = 42, EndDip = 30, MaxTextDip = 380, InsetDip = 4;
    private const uint StateSelected = 0x0001; // ODS_SELECTED
    private const string CheckGlyph = "\uE73E", ChevronGlyph = "\uE76C";
    private readonly StripTheme _theme;
    private readonly uint _dpi;
    private readonly nint _textFont, _labelFont, _glyphFont, _smallGlyphFont;

    public ThemedMenuPainter(StripTheme theme, uint dpi)
    {
        _theme = theme;
        _dpi = dpi;
        _textFont = Font(Px(14), 400, TextFace);
        _labelFont = Font(Px(12), 400, TextFace);
        _glyphFont = Font(Px(IconDip), 400, GlyphFace);
        _smallGlyphFont = Font(Px(10), 400, GlyphFace);
    }

    public void Measure(MeasureItem* size, MenuEntry entry)
    {
        nint hdc = CreateCompatibleDC(0);
        int text = Math.Min(MeasureWidth(hdc, entry.Text, GetFont(entry)), Px(MaxTextDip));
        _ = DeleteDC(hdc);
        size->ItemWidth = (uint)(Px(TextLeftDip) + text + Px(EndDip));
        size->ItemHeight = (uint)Px(entry.IsSeparator ? SeparatorDip : RowDip);
    }

    public void Paint(DrawItem* draw, MenuEntry entry)
    {
        nint hdc = draw->Hdc;
        NativeRect row = draw->Rect;
        PopupColors.Fill(hdc, row.Left, row.Top, row.Right, row.Bottom, _theme.PanelColor);
        _ = SetBkMode(hdc, 1); // TRANSPARENT
        if (entry.IsSeparator)
        {
            int middle = (row.Top + row.Bottom) / 2;
            PopupColors.Fill(hdc, row.Left, middle, row.Right, middle + Math.Max(1, Px(1)), _theme.PanelDivider);
        }
        else { PaintRow(hdc, row, entry, (draw->State & StateSelected) != 0); }

        // Windows draws a black submenu arrow over a finished row. This keeps it away, because the row has its own arrow.
        _ = ThemedMenuNative.ExcludeClipRect(hdc, row.Left, row.Top, row.Right, row.Bottom);
    }

    public void Dispose() => Delete(_textFont, _labelFont, _glyphFont, _smallGlyphFont);

    private void PaintRow(nint hdc, NativeRect row, MenuEntry entry, bool hasSelection)
    {
        // The arrow keys also stop on rows that are off, as in every Windows menu. Such a row gets a frame instead of a filled box.
        bool selected = hasSelection && entry.IsEnabled;
        if (hasSelection && !selected) { PaintFrame(hdc, row); }
        bool isOff = entry is { IsEnabled: false, Id: not 0 };
        Windows.UI.Color glyph = selected ? _theme.SelectionText : isOff ? _theme.PanelDisabledText : _theme.PanelHintText;
        Windows.UI.Color text = entry.IsEnabled && !selected ? _theme.PanelText : glyph;
        if (selected) { FillRounded(hdc, row.Left + Px(InsetDip), row.Top + Px(1), row.Right - Px(InsetDip), row.Bottom - Px(1), Px(8), _theme.SelectionFill); }

        int left = row.Left + Px(SideDip), end = row.Right - Px(SideDip);
        if (entry.SwatchHex is { } hex) { PaintSwatch(hdc, row, left, _theme.ParseAccentOrDefault(hex)); }
        else if (entry.Glyph.Length > 0) { Text(hdc, entry.Glyph, _glyphFont, glyph, left, row.Top, left + Px(IconDip + 4), row.Bottom, 0); }
        Text(hdc, entry.Text, GetFont(entry), text, row.Left + Px(TextLeftDip), row.Top, row.Right - Px(EndDip), row.Bottom, 0);
        string mark = entry.Children is not null ? ChevronGlyph : entry.IsChecked ? CheckGlyph : string.Empty;
        if (mark.Length > 0) { Text(hdc, mark, _smallGlyphFont, glyph, end - Px(14), row.Top, end, row.Bottom, AlignRight); }
    }

    private void PaintFrame(nint hdc, NativeRect row)
    {
        int line = Math.Max(1, Px(1)), left = row.Left + Px(InsetDip), top = row.Top + line, right = row.Right - Px(InsetDip), bottom = row.Bottom - line;
        FillRounded(hdc, left, top, right, bottom, Px(8), _theme.PanelHintText);
        FillRounded(hdc, left + line, top + line, right - line, bottom - line, Px(7), _theme.PanelColor);
    }

    private void PaintSwatch(nint hdc, NativeRect row, int left, Windows.UI.Color color)
    {
        int size = Px(12), top = (row.Top + row.Bottom - size) / 2;
        FillRounded(hdc, left + Px(2), top, left + Px(2) + size, top + size, size, color);
    }

    private nint GetFont(MenuEntry entry) => entry is { Id: 0, Children: null } ? _labelFont : _textFont;

    private int Px(int dip) => DpiScale.DipToPixels(dip, _dpi);
}
