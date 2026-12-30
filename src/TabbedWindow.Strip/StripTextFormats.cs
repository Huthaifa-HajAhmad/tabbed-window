using Windows.Win32.Graphics.DirectWrite;
using TabbedWindow.Core;

namespace TabbedWindow.Strip;

/// <summary>
/// Creates the DirectWrite fonts for the strip and keeps them until the scaling or text size changes.
/// </summary>
internal sealed unsafe class StripTextFormats(IDWriteFactory* factory) : IDisposable
{
    private const string TextFont = "Segoe UI Variable Text";
    private const string IconFont = "Segoe Fluent Icons";
    private (uint Dpi, TabStripStyle Style, int TextSize) _cachedFor;

    public IDWriteTextFormat* Title { get; private set; }
    public IDWriteTextFormat* ActiveTitle { get; private set; }
    public IDWriteTextFormat* Icon { get; private set; }
    public IDWriteTextFormat* Badge { get; private set; }

    public bool Ensure(StripMetrics m)
    {
        (uint, TabStripStyle, int) wanted = (m.Dpi, m.Style, m.Look.TextSizeDips);
        if (_cachedFor == wanted && Title is not null) { return true; }
        Release();
        bool compact = m.Style == TabStripStyle.Compact;
        float titleSize = (compact ? m.Look.TextSizeDips - 1 : m.Look.TextSizeDips) * m.Scale;
        Title = Create(factory, TextFont, titleSize, DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL, isTitle: true);
        ActiveTitle = Create(factory, TextFont, titleSize, DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_SEMI_BOLD, isTitle: true);
        Icon = Create(factory, IconFont, (compact ? 9f : 10f) * m.Scale, DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL, isTitle: false);
        Badge = Create(factory, TextFont, 10f * m.Scale, DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_SEMI_BOLD, isTitle: false);
        _cachedFor = wanted;
        return Title is not null && ActiveTitle is not null && Icon is not null && Badge is not null;
    }

    public void Dispose() => Release();

    /// <summary>Titles are left-aligned and end in "…" when they do not fit. Other text is centered.</summary>
    public static IDWriteTextFormat* Create(IDWriteFactory* factory, string fontFamily, float size, DWRITE_FONT_WEIGHT weight, bool isTitle)
    {
        IDWriteTextFormat* format = null;
        fixed (char* family = fontFamily)
        fixed (char* locale = "en-US")
        {
            factory->CreateTextFormat(family, null, weight, DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, size, locale, &format);
        }

        if (format is null) { return null; }
        format->SetTextAlignment(isTitle ? DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_LEADING : DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_CENTER);
        format->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
        format->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
        if (isTitle) { AddEllipsis(factory, format); }
        return format;
    }

    private static void AddEllipsis(IDWriteFactory* factory, IDWriteTextFormat* format)
    {
        IDWriteInlineObject* ellipsis = null;
        factory->CreateEllipsisTrimmingSign(format, &ellipsis);
        if (ellipsis is null) { return; }
        DWRITE_TRIMMING trim = new() { granularity = DWRITE_TRIMMING_GRANULARITY.DWRITE_TRIMMING_GRANULARITY_CHARACTER };
        format->SetTrimming(&trim, ellipsis);
        ellipsis->Release();
    }

    private void Release()
    {
        if (Title is not null) { Title->Release(); Title = null; }
        if (ActiveTitle is not null) { ActiveTitle->Release(); ActiveTitle = null; }
        if (Icon is not null) { Icon->Release(); Icon = null; }
        if (Badge is not null) { Badge->Release(); Badge = null; }
    }
}
