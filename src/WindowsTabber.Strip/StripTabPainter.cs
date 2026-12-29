using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using WindowsTabber.Core;

namespace WindowsTabber.Strip;

/// <summary>
/// Paints tab app icons (or fallback window glyph), Segoe UI Variable Text titles with ellipsis,
/// hung-app dots, close buttons, overflow chevron+count, reorder insertion bars, and inline notices.
/// </summary>
internal sealed unsafe class StripTabPainter : IDisposable
{
    private const string CloseGlyph = "\uE8BB";
    private const string WindowGlyph = "\uE737";
    private const string ChevronDownGlyph = "\uE70D";

    private struct PaintBrushes(
        ID2D1SolidColorBrush* text, ID2D1SolidColorBrush* muted, ID2D1SolidColorBrush* warn,
        ID2D1SolidColorBrush* closeHover, ID2D1SolidColorBrush* accent)
    {
        public ID2D1SolidColorBrush* Text = text;
        public ID2D1SolidColorBrush* Muted = muted;
        public ID2D1SolidColorBrush* Warn = warn;
        public ID2D1SolidColorBrush* CloseHover = closeHover;
        public ID2D1SolidColorBrush* Accent = accent;
    }

    private readonly IDWriteFactory* _dwriteFactory;
    private IDWriteTextFormat* _titleFormat, _iconFormat, _badgeFormat;
    private uint _cachedDpi;
    private bool _disposed;

    public StripTabPainter(IDWriteFactory* dwriteFactory) => _dwriteFactory = dwriteFactory;

    public void DrawTabs(
        ID2D1DeviceContext* ctx, TabStripViewModel viewModel, StripTheme theme, StripIconCache iconCache,
        OverflowLayoutResult overflow, int widthPx, int heightPx, int hoveredTab, bool hoveredClose,
        bool hoveredOverflow, int? insertIndex, string? noticeText, uint dpi)
    {
        EnsureFormats(dpi);
        if (_titleFormat is null || _iconFormat is null || _badgeFormat is null) { return; }

        float scale = dpi / (float)DpiScale.BaselineDpi;
        PaintBrushes brushes = CreateBrushes(ctx, theme);
        try
        {
            if (brushes.Text is null || brushes.Muted is null || brushes.Warn is null || brushes.CloseHover is null || brushes.Accent is null) { return; }
            // Grayscale antialiasing prevents colored fringes on transparent composition surfaces.
            ctx->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE.D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
            DrawVisibleTabs(ctx, viewModel, theme, iconCache, overflow, widthPx, heightPx, hoveredTab, hoveredClose, dpi, scale, brushes);
            DrawOverlays(ctx, theme, overflow, widthPx, heightPx, hoveredOverflow, insertIndex, noticeText, dpi, scale, brushes);
        }
        finally
        {
            ReleaseBrushes(brushes);
        }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        ReleaseFormats();
    }

    private void DrawOverlays(
        ID2D1DeviceContext* ctx, StripTheme theme, OverflowLayoutResult overflow,
        int widthPx, int heightPx, bool hoveredOverflow, int? insertIndex, string? noticeText,
        uint dpi, float scale, PaintBrushes b)
    {
        if (overflow.ShowOverflowButton)
        {
            PixelRect btn = StripLayout.GetOverflowButtonRectPixels(overflow, widthPx, heightPx, dpi);
            DrawOverflowButton(ctx, btn, overflow.HiddenCount, hoveredOverflow, b, scale);
        }

        if (insertIndex is { } idx)
        {
            float x = StripLayout.GetInsertLineXPixels(idx, overflow, widthPx, dpi);
            D2D_RECT_F bar = new() { left = x - (1f * scale), top = 5f * scale, right = x + (1f * scale), bottom = heightPx - (5f * scale) };
            ctx->FillRectangle(&bar, (ID2D1Brush*)b.Accent);
        }

        if (!string.IsNullOrEmpty(noticeText)) { DrawNoticePill(ctx, theme, noticeText, widthPx, heightPx, scale); }
    }

    private void DrawVisibleTabs(
        ID2D1DeviceContext* ctx, TabStripViewModel model, StripTheme theme, StripIconCache iconCache,
        OverflowLayoutResult overflow, int widthPx, int heightPx, int hoveredTab, bool hoveredClose,
        uint dpi, float scale, PaintBrushes b)
    {
        for (int i = 0; i < overflow.VisibleCount; i++)
        {
            int tabIndex = overflow.VisibleStart + i;
            if (tabIndex < 0 || tabIndex >= model.Items.Count) { continue; }
            PixelRect tab = StripLayout.GetVisibleTabRectPixels(tabIndex, overflow, widthPx, heightPx, dpi);
            PixelRect close = StripLayout.GetCloseRectPixels(tab, dpi);
            DrawSingleTab(ctx, model.Items[tabIndex], theme, iconCache, tab, close, hoveredTab == tabIndex, hoveredClose, b, scale);
        }
    }

    private void DrawSingleTab(
        ID2D1DeviceContext* ctx, TabStripItem item, StripTheme theme, StripIconCache iconCache,
        PixelRect tab, PixelRect close, bool isHovered, bool isCloseHovered, PaintBrushes b, float scale)
    {
        bool useActiveText = item.IsActive || (isHovered && theme.IsHighContrast);
        ID2D1Brush* fgBrush = useActiveText ? (ID2D1Brush*)b.Text : (ID2D1Brush*)b.Muted;
        D2D_RECT_F iconRect = DrawTabIcon(ctx, item, iconCache, tab, fgBrush, b.Warn, scale);

        bool showClose = item.IsActive || isHovered;
        float textLeft = iconRect.right + (6f * scale);
        float textRight = showClose ? close.Left - (2f * scale) : tab.Right - (8f * scale);
        D2D_RECT_F layout = new() { left = textLeft, top = tab.Top, right = Math.Max(textLeft, textRight), bottom = tab.Bottom };
        string label = string.IsNullOrWhiteSpace(item.Title) ? "Window" : item.Title;
        fixed (char* pLabel = label)
        {
            ctx->DrawText(pLabel, (uint)label.Length, _titleFormat, &layout, fgBrush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_CLIP, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
        }

        if (showClose) { DrawCloseGlyph(ctx, close, isHovered && isCloseHovered, b, scale); }
    }

    private D2D_RECT_F DrawTabIcon(
        ID2D1DeviceContext* ctx, TabStripItem item, StripIconCache iconCache,
        PixelRect tab, ID2D1Brush* fgBrush, ID2D1SolidColorBrush* warnBrush, float scale)
    {
        float iconSize = StripLayout.AppIconSizeDip * scale;
        float iconLeft = tab.Left + (8f * scale);
        float iconTop = tab.Top + ((tab.Height - iconSize) / 2f);
        D2D_RECT_F iconRect = new() { left = iconLeft, top = iconTop, right = iconLeft + iconSize, bottom = iconTop + iconSize };

        ID2D1Bitmap* bmp = iconCache.GetBitmap(ctx, item.IconKey);
        if (bmp is not null) { ctx->DrawBitmap(bmp, &iconRect, 1f, D2D1_BITMAP_INTERPOLATION_MODE.D2D1_BITMAP_INTERPOLATION_MODE_LINEAR, null); }
        else { fixed (char* g = WindowGlyph) { ctx->DrawText(g, 1, _iconFormat, &iconRect, fgBrush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL); } }

        if (item.IsUnresponsive)
        {
            D2D1_ELLIPSE dot = new() { point = new() { x = iconRect.right - (1f * scale), y = iconRect.bottom - (1f * scale) }, radiusX = 3f * scale, radiusY = 3f * scale };
            ctx->FillEllipse(&dot, (ID2D1Brush*)warnBrush);
        }
        return iconRect;
    }

    private void DrawCloseGlyph(ID2D1DeviceContext* ctx, PixelRect close, bool closeHot, PaintBrushes b, float scale)
    {
        if (closeHot)
        {
            D2D1_ROUNDED_RECT hoverBox = new() { rect = new() { left = close.Left, top = close.Top, right = close.Right, bottom = close.Bottom }, radiusX = 4f * scale, radiusY = 4f * scale };
            ctx->FillRoundedRectangle(&hoverBox, (ID2D1Brush*)b.CloseHover);
        }
        D2D_RECT_F closeRect = new() { left = close.Left, top = close.Top, right = close.Right, bottom = close.Bottom };
        fixed (char* glyph = CloseGlyph)
        {
            ctx->DrawText(glyph, 1, _iconFormat, &closeRect, closeHot ? (ID2D1Brush*)b.Text : (ID2D1Brush*)b.Muted, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
        }
    }

    private void DrawOverflowButton(ID2D1DeviceContext* ctx, PixelRect btn, int hiddenCount, bool hovered, PaintBrushes b, float scale)
    {
        if (hovered)
        {
            D2D1_ROUNDED_RECT box = new() { rect = new() { left = btn.Left, top = btn.Top, right = btn.Right, bottom = btn.Bottom }, radiusX = 4f * scale, radiusY = 4f * scale };
            ctx->FillRoundedRectangle(&box, (ID2D1Brush*)b.CloseHover);
        }
        ID2D1Brush* fg = hovered ? (ID2D1Brush*)b.Text : (ID2D1Brush*)b.Muted;
        string countText = $"+{hiddenCount}";
        D2D_RECT_F topRect = new() { left = btn.Left, top = btn.Top + (1f * scale), right = btn.Right, bottom = btn.Top + (btn.Height * 0.56f) };
        D2D_RECT_F botRect = new() { left = btn.Left, top = btn.Top + (btn.Height * 0.44f), right = btn.Right, bottom = btn.Bottom - (1f * scale) };
        fixed (char* pCount = countText) { ctx->DrawText(pCount, (uint)countText.Length, _badgeFormat, &topRect, fg, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL); }
        fixed (char* pChev = ChevronDownGlyph) { ctx->DrawText(pChev, 1, _iconFormat, &botRect, fg, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL); }
    }

    private void DrawNoticePill(ID2D1DeviceContext* ctx, StripTheme theme, string text, int widthPx, int heightPx, float scale)
    {
        D2D1_COLOR_F bg = theme.NoticeBg, fg = theme.NoticeText;
        ID2D1SolidColorBrush* bgBrush = null, fgBrush = null;
        try
        {
            ctx->CreateSolidColorBrush(&bg, null, &bgBrush);
            ctx->CreateSolidColorBrush(&fg, null, &fgBrush);
            if (bgBrush is null || fgBrush is null) { return; }
            float pillW = Math.Min(widthPx - (16f * scale), Math.Max(140f * scale, (text.Length * 6.8f * scale) + (20f * scale)));
            float right = widthPx - (8f * scale), left = Math.Max(8f * scale, right - pillW);
            D2D1_ROUNDED_RECT rr = new() { rect = new() { left = left, top = 5f * scale, right = right, bottom = heightPx - (5f * scale) }, radiusX = 5f * scale, radiusY = 5f * scale };
            ctx->FillRoundedRectangle(&rr, (ID2D1Brush*)bgBrush);
            D2D_RECT_F tr = new() { left = left + (10f * scale), top = rr.rect.top, right = right - (10f * scale), bottom = rr.rect.bottom };
            fixed (char* pText = text) { ctx->DrawText(pText, (uint)text.Length, _titleFormat, &tr, (ID2D1Brush*)fgBrush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_CLIP, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL); }
        }
        finally
        {
            if (fgBrush is not null) { fgBrush->Release(); }
            if (bgBrush is not null) { bgBrush->Release(); }
        }
    }

    private static PaintBrushes CreateBrushes(ID2D1DeviceContext* ctx, StripTheme theme)
    {
        D2D1_COLOR_F tc = theme.ActiveText, mc = theme.MutedText, wc = StripTheme.WarningDot, hc = theme.CloseHoverFill, ac = theme.AccentColorF;
        ID2D1SolidColorBrush* t = null, m = null, w = null, h = null, a = null;
        ctx->CreateSolidColorBrush(&tc, null, &t);
        ctx->CreateSolidColorBrush(&mc, null, &m);
        ctx->CreateSolidColorBrush(&wc, null, &w);
        ctx->CreateSolidColorBrush(&hc, null, &h);
        ctx->CreateSolidColorBrush(&ac, null, &a);
        return new PaintBrushes(t, m, w, h, a);
    }

    private static void ReleaseBrushes(PaintBrushes b)
    {
        if (b.Accent is not null) { b.Accent->Release(); }
        if (b.CloseHover is not null) { b.CloseHover->Release(); }
        if (b.Warn is not null) { b.Warn->Release(); }
        if (b.Muted is not null) { b.Muted->Release(); }
        if (b.Text is not null) { b.Text->Release(); }
    }

    private void EnsureFormats(uint dpi)
    {
        if (_cachedDpi == dpi && _titleFormat is not null && _iconFormat is not null && _badgeFormat is not null) { return; }
        ReleaseFormats();
        float scale = dpi / (float)DpiScale.BaselineDpi;
        _titleFormat = CreateFormat("Segoe UI Variable Text", 12f * scale, DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_LEADING, withEllipsis: true);
        _iconFormat = CreateFormat("Segoe Fluent Icons", 10f * scale, DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_CENTER, withEllipsis: false);
        _badgeFormat = CreateFormat("Segoe UI Variable Text", 9.5f * scale, DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_CENTER, withEllipsis: false);
        _cachedDpi = dpi;
    }

    private void ReleaseFormats()
    {
        if (_titleFormat is not null) { _titleFormat->Release(); _titleFormat = null; }
        if (_iconFormat is not null) { _iconFormat->Release(); _iconFormat = null; }
        if (_badgeFormat is not null) { _badgeFormat->Release(); _badgeFormat = null; }
    }

    private IDWriteTextFormat* CreateFormat(string fontFamily, float fontSize, DWRITE_TEXT_ALIGNMENT align, bool withEllipsis)
    {
        IDWriteTextFormat* format = null;
        fixed (char* family = fontFamily)
        fixed (char* locale = "en-US")
        {
            _dwriteFactory->CreateTextFormat(family, null, DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL, DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, fontSize, locale, &format);
        }
        if (format is null) { return null; }
        format->SetTextAlignment(align);
        format->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
        format->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
        if (withEllipsis)
        {
            IDWriteInlineObject* ellipsis = null;
            _dwriteFactory->CreateEllipsisTrimmingSign(format, &ellipsis);
            if (ellipsis is not null)
            {
                DWRITE_TRIMMING trimming = new() { granularity = DWRITE_TRIMMING_GRANULARITY.DWRITE_TRIMMING_GRANULARITY_CHARACTER };
                format->SetTrimming(&trimming, ellipsis);
                ellipsis->Release();
            }
        }
        return format;
    }
}
