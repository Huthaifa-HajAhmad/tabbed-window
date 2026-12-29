using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using WindowsTabber.Core;

namespace WindowsTabber.Strip;

/// <summary>
/// Paints tab titles (Segoe UI Variable Text with character ellipsis), unresponsive dots,
/// and close buttons (Segoe Fluent Icons U+E8BB with rounded-square hover fill).
/// Caches DirectWrite text formats per DPI and disposes them cleanly.
/// </summary>
internal sealed unsafe class StripTabPainter : IDisposable
{
    private const string CloseGlyph = "\uE8BB";
    private readonly IDWriteFactory* _dwriteFactory;
    private IDWriteTextFormat* _titleFormat;
    private IDWriteTextFormat* _iconFormat;
    private uint _cachedDpi;
    private bool _disposed;

    public StripTabPainter(IDWriteFactory* dwriteFactory) => _dwriteFactory = dwriteFactory;

    public void DrawTabs(
        ID2D1DeviceContext* ctx,
        TabStripViewModel viewModel,
        StripTheme theme,
        int widthPx,
        int heightPx,
        int hoveredTab,
        bool hoveredClose,
        uint dpi)
    {
        EnsureFormats(dpi);
        if (_titleFormat is null || _iconFormat is null) { return; }

        D2D1_COLOR_F textColor = theme.ActiveText;
        D2D1_COLOR_F mutedColor = theme.MutedText;
        D2D1_COLOR_F warnColor = StripTheme.WarningDot;
        D2D1_COLOR_F closeHoverColor = theme.CloseHoverFill;
        float scale = dpi / (float)DpiScale.BaselineDpi;

        ID2D1SolidColorBrush* textBrush = null;
        ID2D1SolidColorBrush* mutedBrush = null;
        ID2D1SolidColorBrush* warnBrush = null;
        ID2D1SolidColorBrush* closeHoverBrush = null;

        try
        {
            // CsWin32 generates throwing void wrappers for these COM factory methods under allowMarshaling=false.
            ctx->CreateSolidColorBrush(&textColor, null, &textBrush);
            ctx->CreateSolidColorBrush(&mutedColor, null, &mutedBrush);
            ctx->CreateSolidColorBrush(&warnColor, null, &warnBrush);
            ctx->CreateSolidColorBrush(&closeHoverColor, null, &closeHoverBrush);
            if (textBrush is null || mutedBrush is null || warnBrush is null || closeHoverBrush is null) { return; }

            // Grayscale antialiasing prevents colored fringes on transparent composition surfaces.
            ctx->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE.D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
            DrawTabLoop(ctx, viewModel, widthPx, heightPx, hoveredTab, hoveredClose, dpi, scale, textBrush, mutedBrush, warnBrush, closeHoverBrush);
        }
        finally
        {
            if (closeHoverBrush is not null) { closeHoverBrush->Release(); }
            if (warnBrush is not null) { warnBrush->Release(); }
            if (mutedBrush is not null) { mutedBrush->Release(); }
            if (textBrush is not null) { textBrush->Release(); }
        }
    }

    private void DrawTabLoop(
        ID2D1DeviceContext* ctx,
        TabStripViewModel viewModel,
        int widthPx,
        int heightPx,
        int hoveredTab,
        bool hoveredClose,
        uint dpi,
        float scale,
        ID2D1SolidColorBrush* textBrush,
        ID2D1SolidColorBrush* mutedBrush,
        ID2D1SolidColorBrush* warnBrush,
        ID2D1SolidColorBrush* closeHoverBrush)
    {
        int count = viewModel.Items.Count;
        for (int i = 0; i < count; i++)
        {
            PixelRect tab = StripLayout.GetTabRectPixels(i, count, widthPx, heightPx, dpi);
            PixelRect close = StripLayout.GetCloseRectPixels(tab, dpi);
            DrawSingleTab(ctx, viewModel.Items[i], tab, close, hoveredTab == i, hoveredClose, textBrush, mutedBrush, warnBrush, closeHoverBrush, scale);
        }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        ReleaseFormats();
    }

    private void EnsureFormats(uint dpi)
    {
        if (_cachedDpi == dpi && _titleFormat is not null && _iconFormat is not null) { return; }
        ReleaseFormats();
        float scale = dpi / (float)DpiScale.BaselineDpi;
        _titleFormat = CreateTitleFormat(scale);
        _iconFormat = CreateIconFormat(scale);
        _cachedDpi = dpi;
    }

    private void ReleaseFormats()
    {
        if (_titleFormat is not null) { _titleFormat->Release(); _titleFormat = null; }
        if (_iconFormat is not null) { _iconFormat->Release(); _iconFormat = null; }
    }

    private IDWriteTextFormat* CreateTitleFormat(float scale)
    {
        IDWriteTextFormat* format = null;
        fixed (char* family = "Segoe UI Variable Text")
        fixed (char* locale = "en-US")
        {
            _dwriteFactory->CreateTextFormat(family, null, DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL, DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, 12f * scale, locale, &format);
        }

        if (format is null) { return null; }
        format->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
        format->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);

        IDWriteInlineObject* ellipsis = null;
        _dwriteFactory->CreateEllipsisTrimmingSign(format, &ellipsis);
        if (ellipsis is not null)
        {
            DWRITE_TRIMMING trimming = new() { granularity = DWRITE_TRIMMING_GRANULARITY.DWRITE_TRIMMING_GRANULARITY_CHARACTER };
            format->SetTrimming(&trimming, ellipsis);
            ellipsis->Release();
        }

        return format;
    }

    private IDWriteTextFormat* CreateIconFormat(float scale)
    {
        IDWriteTextFormat* format = null;
        fixed (char* family = "Segoe Fluent Icons")
        fixed (char* locale = "en-US")
        {
            _dwriteFactory->CreateTextFormat(family, null, DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL, DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, 10f * scale, locale, &format);
        }

        if (format is null) { return null; }
        format->SetTextAlignment(DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_CENTER);
        format->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
        format->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
        return format;
    }

    private void DrawSingleTab(
        ID2D1DeviceContext* ctx,
        TabStripItem item,
        PixelRect tab,
        PixelRect close,
        bool isHovered,
        bool isCloseHovered,
        ID2D1SolidColorBrush* textBrush,
        ID2D1SolidColorBrush* mutedBrush,
        ID2D1SolidColorBrush* warnBrush,
        ID2D1SolidColorBrush* closeHoverBrush,
        float scale)
    {
        bool showClose = item.IsActive || isHovered;
        float textLeft = tab.Left + (item.IsUnresponsive ? 16f * scale : 10f * scale);
        float textRight = showClose ? close.Left - (2f * scale) : tab.Right - (8f * scale);
        D2D_RECT_F layout = new() { left = textLeft, top = tab.Top, right = Math.Max(textLeft, textRight), bottom = tab.Bottom };
        string label = string.IsNullOrWhiteSpace(item.Title) ? "Window" : item.Title;

        fixed (char* pLabel = label)
        {
            ctx->DrawText(pLabel, (uint)label.Length, _titleFormat, &layout, item.IsActive ? (ID2D1Brush*)textBrush : (ID2D1Brush*)mutedBrush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_CLIP, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
        }

        if (item.IsUnresponsive)
        {
            D2D1_ELLIPSE dot = new() { point = new() { x = tab.Left + (8f * scale), y = (tab.Top + tab.Bottom) / 2f }, radiusX = 3f * scale, radiusY = 3f * scale };
            ctx->FillEllipse(&dot, (ID2D1Brush*)warnBrush);
        }

        if (!showClose) { return; }
        if (isHovered && isCloseHovered)
        {
            D2D1_ROUNDED_RECT hoverBox = new()
            {
                rect = new() { left = close.Left, top = close.Top, right = close.Right, bottom = close.Bottom },
                radiusX = 4f * scale,
                radiusY = 4f * scale
            };
            ctx->FillRoundedRectangle(&hoverBox, (ID2D1Brush*)closeHoverBrush);
        }

        D2D_RECT_F closeRect = new() { left = close.Left, top = close.Top, right = close.Right, bottom = close.Bottom };
        fixed (char* glyph = CloseGlyph)
        {
            ctx->DrawText(glyph, 1, _iconFormat, &closeRect, isHovered && isCloseHovered ? (ID2D1Brush*)textBrush : (ID2D1Brush*)mutedBrush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
        }
    }
}
