using TabbedWindow.Core;
using static TabbedWindow.Strip.PopupDrawing;
using static TabbedWindow.Strip.SearchablePickerNative;

namespace TabbedWindow.Strip;

/// <summary>
/// Draws the search row and the result rows of <see cref="SearchablePickerWindow"/> with GDI,
/// the drawing system that standard Windows list boxes use.
/// </summary>
internal sealed unsafe class PickerPainter(StripTheme theme) : IDisposable
{
    public const int SearchRowDip = 48, SearchTextLeftDip = 46, RowDip = 36, SectionDip = 28;
    private const int IconDip = 16, SideDip = 16, RowInsetDip = 6;
    private const int OdsSelected = 0x0001;
    private const string SearchGlyph = "\uE721", WindowGlyph = "\uE737";

    private nint _textFont, _strongFont, _smallFont, _glyphFont;
    private uint _dpi;

    /// <summary>
    /// Creates the fonts for a display scaling. The text controls get the new font before the old one is deleted,
    /// because a control must never keep a deleted font.
    /// </summary>
    public void SetDpi(uint dpi, Action<nint> useTextFont)
    {
        if (_dpi == dpi) { return; }
        nint[] old = [_textFont, _strongFont, _smallFont, _glyphFont];
        _dpi = dpi;
        _textFont = Font(Px(14), 400, TextFace);
        _strongFont = Font(Px(14), 600, TextFace);
        _smallFont = Font(Px(12), 400, TextFace);
        _glyphFont = Font(Px(16), 400, GlyphFace);
        useTextFont(_textFont);
        Delete(old);
    }

    public int RowHeight(bool startsSection) => Px(RowDip) + (startsSection ? Px(SectionDip) : 0);

    public void PaintSearchRow(nint hdc, int width)
    {
        _ = SetBkMode(hdc, 1); // TRANSPARENT
        Text(hdc, SearchGlyph, _glyphFont, theme.PanelHintText, Px(SideDip), 0, Px(SearchTextLeftDip), Px(SearchRowDip), 0);
        PopupColors.Fill(hdc, 0, Px(SearchRowDip), width, Px(SearchRowDip) + Math.Max(1, Px(1)), theme.PanelDivider);
    }

    public void PaintEmptyText(nint hdc, string message, int width)
    {
        int top = Px(SearchRowDip);
        Text(hdc, message, _textFont, theme.PanelHintText, Px(SideDip), top, width - Px(SideDip), top + Px(SectionDip + RowDip), AlignCenter);
    }

    public void PaintRow(DrawItem* draw, PickerItem item, bool startsSection)
    {
        nint hdc = draw->Hdc;
        NativeRect row = draw->Rect;
        bool selected = (draw->State & OdsSelected) != 0;
        PopupColors.Fill(hdc, row.Left, row.Top, row.Right, row.Bottom, theme.PanelColor);
        _ = SetBkMode(hdc, 1);
        if (startsSection)
        {
            Text(hdc, item.Section, _smallFont, theme.PanelHintText, row.Left + Px(SideDip), row.Top + Px(6), row.Right - Px(SideDip), row.Top + Px(SectionDip), 0);
            row.Top += Px(SectionDip);
        }

        if (selected) { FillRounded(hdc, row.Left + Px(RowInsetDip), row.Top, row.Right - Px(RowInsetDip), row.Bottom, Px(10), theme.SelectionFill); }
        PaintRowContent(hdc, row, item, selected);
    }

    public void Dispose()
    {
        Delete(_textFont, _strongFont, _smallFont, _glyphFont);
        _textFont = _strongFont = _smallFont = _glyphFont = 0;
    }

    private void PaintRowContent(nint hdc, NativeRect row, PickerItem item, bool selected)
    {
        Windows.UI.Color titleColor = selected ? theme.SelectionText : theme.PanelText;
        Windows.UI.Color hintColor = selected ? theme.SelectionText : theme.PanelHintText;
        int left = row.Left + Px(SideDip), right = row.Right - Px(SideDip);
        PaintIcon(hdc, item, left, row, hintColor);
        left += Px(IconDip + 12);

        int hintWidth = MeasureHint(hdc, item.Subtitle, (right - left) / 2);
        if (hintWidth > 0)
        {
            Text(hdc, item.Subtitle, _smallFont, hintColor, right - hintWidth, row.Top, right, row.Bottom, AlignRight);
            right -= hintWidth + Px(12);
        }

        Text(hdc, item.Title, item.IsHighlighted ? _strongFont : _textFont, titleColor, left, row.Top, right, row.Bottom, 0);
    }

    private void PaintIcon(nint hdc, PickerItem item, int left, NativeRect row, Windows.UI.Color glyphColor)
    {
        int size = Px(IconDip);
        int top = row.Top + ((row.Bottom - row.Top - size) / 2);
        if (item.Icon?.Invoke() is { } bitmap) { PickerIconBlitter.Draw(hdc, bitmap, left, top, size); return; }
        string glyph = item.Glyph.Length > 0 ? item.Glyph : item.Icon is null ? string.Empty : WindowGlyph;
        if (glyph.Length > 0) { Text(hdc, glyph, _glyphFont, glyphColor, left, row.Top, left + Px(IconDip + 4), row.Bottom, 0); }
    }

    private int MeasureHint(nint hdc, string hint, int maximum) =>
        hint.Length == 0 ? 0 : Math.Min(MeasureWidth(hdc, hint, _smallFont) + 1, maximum);

    private int Px(int dip) => DpiScale.DipToPixels(dip, _dpi);
}
