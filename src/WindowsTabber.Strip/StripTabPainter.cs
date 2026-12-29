using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using WindowsTabber.Core;

namespace WindowsTabber.Strip;

/// <summary>
/// Paints compact pinned icon tabs, unpinned app icons/titles, per-tab accent indicators,
/// auto-group badges, hung-app dots, close buttons, overflow chevron+count, reorder bars, and notices.
/// </summary>
internal sealed unsafe class StripTabPainter : IDisposable
{
    private const string CloseGlyph = "\uE8BB";
    private const string WindowGlyph = "\uE737";
    private const string ChevronDownGlyph = "\uE70D";

    private struct PaintBrushes(
        ID2D1SolidColorBrush* text, ID2D1SolidColorBrush* muted, ID2D1SolidColorBrush* warn,
        ID2D1SolidColorBrush* closeHover, ID2D1SolidColorBrush* accent, ID2D1SolidColorBrush* divider)
    {
        public ID2D1SolidColorBrush* Text = text, Muted = muted, Warn = warn;
        public ID2D1SolidColorBrush* CloseHover = closeHover, Accent = accent, Divider = divider;
    }

    private readonly IDWriteFactory* _dwriteFactory;
    private IDWriteTextFormat* _titleFormat, _iconFormat, _badgeFormat;
    private uint _cachedDpi;
    private TabStripStyle _cachedStyle;
    private bool _disposed;

    public StripTabPainter(IDWriteFactory* dwriteFactory) => _dwriteFactory = dwriteFactory;

    public void DrawTabs(
        ID2D1DeviceContext* ctx, TabStripViewModel viewModel, StripTheme theme, StripIconCache iconCache,
        OverflowLayoutResult overflow, int widthPx, int heightPx, int hoveredTab, bool hoveredClose,
        bool hoveredOverflow, int? insertIndex, string? noticeText, uint dpi)
    {
        EnsureFormats(dpi, theme.TabStyle);
        if (_titleFormat is null || _iconFormat is null || _badgeFormat is null) { return; }

        float scale = dpi / (float)DpiScale.BaselineDpi;
        PaintBrushes brushes = CreateBrushes(ctx, theme);
        try
        {
            if (brushes.Text is null || brushes.Muted is null || brushes.Warn is null || brushes.CloseHover is null || brushes.Accent is null || brushes.Divider is null) { return; }
            ctx->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE.D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
            DrawPinnedTabs(ctx, viewModel, theme, iconCache, overflow, widthPx, heightPx, hoveredTab, dpi, scale, brushes);
            DrawPinnedDivider(ctx, overflow, heightPx, dpi, scale, brushes.Divider);
            DrawUnpinnedTabs(ctx, viewModel, theme, iconCache, overflow, widthPx, heightPx, hoveredTab, hoveredClose, dpi, scale, brushes);
            DrawOverlays(ctx, theme, overflow, widthPx, heightPx, hoveredOverflow, insertIndex, noticeText, dpi, scale, brushes);
        }
        finally { ReleaseBrushes(brushes); }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        ReleaseFormats();
    }

    private void DrawPinnedTabs(
        ID2D1DeviceContext* ctx, TabStripViewModel model, StripTheme theme, StripIconCache iconCache,
        OverflowLayoutResult overflow, int widthPx, int heightPx, int hoveredTab, uint dpi, float scale, PaintBrushes b)
    {
        for (int i = 0; i < overflow.PinnedVisibleCount && i < model.Items.Count; i++)
        {
            TabStripItem item = model.Items[i];
            PixelRect tab = StripLayout.GetVisibleTabRectPixels(i, overflow, widthPx, heightPx, dpi);
            float iconSize = (theme.TabStyle == TabStripStyle.Compact ? 14f : StripLayout.AppIconSizeDip) * scale;
            D2D_RECT_F iconRect = new()
            {
                left = tab.Left + ((tab.Width - iconSize) * 0.5f),
                top = tab.Top + ((tab.Height - iconSize) * 0.5f),
                right = tab.Left + ((tab.Width + iconSize) * 0.5f),
                bottom = tab.Top + ((tab.Height + iconSize) * 0.5f)
            };
            ID2D1Brush* fg = item.IsActive || (hoveredTab == i && theme.IsHighContrast) ? (ID2D1Brush*)b.Text : (ID2D1Brush*)b.Muted;
            DrawIconGlyphOrBitmap(ctx, item, iconCache, iconRect, fg, b.Warn, scale);
            DrawTabAccentBar(ctx, item, theme, tab, isPinned: true, scale, b.Accent);
        }
    }

    private static void DrawPinnedDivider(ID2D1DeviceContext* ctx, OverflowLayoutResult overflow, int heightPx, uint dpi, float scale, ID2D1SolidColorBrush* divider)
    {
        if (StripLayout.GetPinnedDividerXPixels(overflow, dpi) is not { } x) { return; }
        D2D_RECT_F bar = new() { left = x - (0.5f * scale), top = 8f * scale, right = x + (0.5f * scale), bottom = heightPx - (8f * scale) };
        ctx->FillRectangle(&bar, (ID2D1Brush*)divider);
    }

    private void DrawUnpinnedTabs(
        ID2D1DeviceContext* ctx, TabStripViewModel model, StripTheme theme, StripIconCache iconCache,
        OverflowLayoutResult overflow, int widthPx, int heightPx, int hoveredTab, bool hoveredClose, uint dpi, float scale, PaintBrushes b)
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
        DrawTabAccentBar(ctx, item, theme, tab, isPinned: false, scale, b.Accent);
        ID2D1Brush* fgBrush = item.IsActive || (isHovered && theme.IsHighContrast) ? (ID2D1Brush*)b.Text : (ID2D1Brush*)b.Muted;
        float iconSize = (theme.TabStyle == TabStripStyle.Compact ? 14f : StripLayout.AppIconSizeDip) * scale;
        float iconLeft = tab.Left + ((string.IsNullOrEmpty(item.AccentColorHex) ? 8f : 10f) * scale);
        float iconTop = tab.Top + ((tab.Height - iconSize) * 0.5f);
        D2D_RECT_F iconRect = new() { left = iconLeft, top = iconTop, right = iconLeft + iconSize, bottom = iconTop + iconSize };
        DrawIconGlyphOrBitmap(ctx, item, iconCache, iconRect, fgBrush, b.Warn, scale);

        bool showClose = item.IsActive || isHovered;
        float textLeft = iconRect.right + (6f * scale);
        float textRight = showClose ? close.Left - (2f * scale) : tab.Right - (8f * scale);
        if (!string.IsNullOrWhiteSpace(item.AutoGroupedRuleName))
        {
            float badgeX = textRight - (5f * scale);
            D2D1_ELLIPSE dot = new() { point = new() { x = badgeX, y = tab.Top + (tab.Height * 0.5f) }, radiusX = 2.5f * scale, radiusY = 2.5f * scale };
            ctx->FillEllipse(&dot, (ID2D1Brush*)b.Accent);
            textRight -= 10f * scale;
        }

        D2D_RECT_F layout = new() { left = textLeft, top = tab.Top, right = Math.Max(textLeft, textRight), bottom = tab.Bottom };
        string label = string.IsNullOrWhiteSpace(item.Title) ? "Window" : item.Title;
        fixed (char* pLabel = label)
        {
            ctx->DrawText(pLabel, (uint)label.Length, _titleFormat, &layout, fgBrush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_CLIP, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
        }

        if (showClose) { DrawCloseGlyph(ctx, close, isHovered && isCloseHovered, b, scale); }
    }

    private static void DrawTabAccentBar(ID2D1DeviceContext* ctx, TabStripItem item, StripTheme theme, PixelRect tab, bool isPinned, float scale, ID2D1SolidColorBrush* fallback)
    {
        if (theme.IsHighContrast || StripTheme.TryToD2DColor(item.AccentColorHex) is not { } color) { return; }
        ID2D1SolidColorBrush* brush = null;
        ctx->CreateSolidColorBrush(&color, null, &brush);
        ID2D1Brush* use = brush is not null ? (ID2D1Brush*)brush : (ID2D1Brush*)fallback;
        try
        {
            D2D_RECT_F bar = isPinned
                ? new() { left = tab.Left + (7f * scale), top = tab.Bottom - (3f * scale), right = tab.Right - (7f * scale), bottom = tab.Bottom - (1f * scale) }
                : new() { left = tab.Left + (2f * scale), top = tab.Top + (6f * scale), right = tab.Left + (5f * scale), bottom = tab.Bottom - (6f * scale) };
            ctx->FillRectangle(&bar, use);
        }
        finally { if (brush is not null) { brush->Release(); } }
    }

    private void DrawIconGlyphOrBitmap(
        ID2D1DeviceContext* ctx, TabStripItem item, StripIconCache iconCache,
        D2D_RECT_F iconRect, ID2D1Brush* fgBrush, ID2D1SolidColorBrush* warnBrush, float scale)
    {
        ID2D1Bitmap* bmp = iconCache.GetBitmap(ctx, item.IconKey);
        if (bmp is not null) { ctx->DrawBitmap(bmp, &iconRect, 1f, D2D1_BITMAP_INTERPOLATION_MODE.D2D1_BITMAP_INTERPOLATION_MODE_LINEAR, null); }
        else { fixed (char* g = WindowGlyph) { ctx->DrawText(g, 1, _iconFormat, &iconRect, fgBrush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL); } }

        if (item.IsUnresponsive)
        {
            D2D1_ELLIPSE dot = new() { point = new() { x = iconRect.right - (1f * scale), y = iconRect.bottom - (1f * scale) }, radiusX = 3f * scale, radiusY = 3f * scale };
            ctx->FillEllipse(&dot, (ID2D1Brush*)warnBrush);
        }
    }

    private void DrawOverlays(
        ID2D1DeviceContext* ctx, StripTheme theme, OverflowLayoutResult overflow,
        int widthPx, int heightPx, bool hoveredOverflow, int? insertIndex, string? noticeText, uint dpi, float scale, PaintBrushes b)
    {
        if (overflow.ShowOverflowButton) { DrawOverflowButton(ctx, StripLayout.GetOverflowButtonRectPixels(overflow, widthPx, heightPx, dpi), overflow.HiddenCount, hoveredOverflow, b, scale); }
        if (insertIndex is { } idx)
        {
            float x = StripLayout.GetInsertLineXPixels(idx, overflow, widthPx, dpi);
            D2D_RECT_F bar = new() { left = x - (1f * scale), top = 5f * scale, right = x + (1f * scale), bottom = heightPx - (5f * scale) };
            ctx->FillRectangle(&bar, (ID2D1Brush*)b.Accent);
        }
        if (!string.IsNullOrEmpty(noticeText)) { DrawNoticePill(ctx, theme, noticeText, widthPx, heightPx, scale); }
    }

    private void DrawCloseGlyph(ID2D1DeviceContext* ctx, PixelRect close, bool closeHot, PaintBrushes b, float scale)
    {
        if (closeHot)
        {
            D2D1_ROUNDED_RECT hoverBox = new() { rect = new() { left = close.Left, top = close.Top, right = close.Right, bottom = close.Bottom }, radiusX = 4f * scale, radiusY = 4f * scale };
            ctx->FillRoundedRectangle(&hoverBox, (ID2D1Brush*)b.CloseHover);
        }
        D2D_RECT_F closeRect = new() { left = close.Left, top = close.Top, right = close.Right, bottom = close.Bottom };
        fixed (char* glyph = CloseGlyph) { ctx->DrawText(glyph, 1, _iconFormat, &closeRect, closeHot ? (ID2D1Brush*)b.Text : (ID2D1Brush*)b.Muted, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_NONE, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL); }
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
            D2D1_ROUNDED_RECT rr = new() { rect = new() { left = left, top = 4f * scale, right = right, bottom = heightPx - (4f * scale) }, radiusX = 5f * scale, radiusY = 5f * scale };
            ctx->FillRoundedRectangle(&rr, (ID2D1Brush*)bgBrush);
            D2D_RECT_F tr = new() { left = left + (10f * scale), top = rr.rect.top, right = right - (10f * scale), bottom = rr.rect.bottom };
            fixed (char* pText = text) { ctx->DrawText(pText, (uint)text.Length, _titleFormat, &tr, (ID2D1Brush*)fgBrush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_CLIP, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL); }
        }
        finally { if (fgBrush is not null) { fgBrush->Release(); } if (bgBrush is not null) { bgBrush->Release(); } }
    }

    private static PaintBrushes CreateBrushes(ID2D1DeviceContext* ctx, StripTheme theme)
    {
        D2D1_COLOR_F tc = theme.ActiveText, mc = theme.MutedText, wc = StripTheme.WarningDot, hc = theme.CloseHoverFill, ac = theme.AccentColorF, dc = theme.DividerColorF;
        ID2D1SolidColorBrush* t = null, m = null, w = null, h = null, a = null, d = null;
        ctx->CreateSolidColorBrush(&tc, null, &t); ctx->CreateSolidColorBrush(&mc, null, &m); ctx->CreateSolidColorBrush(&wc, null, &w);
        ctx->CreateSolidColorBrush(&hc, null, &h); ctx->CreateSolidColorBrush(&ac, null, &a); ctx->CreateSolidColorBrush(&dc, null, &d);
        return new PaintBrushes(t, m, w, h, a, d);
    }

    private static void ReleaseBrushes(PaintBrushes b)
    {
        if (b.Divider is not null) { b.Divider->Release(); }
        if (b.Accent is not null) { b.Accent->Release(); }
        if (b.CloseHover is not null) { b.CloseHover->Release(); }
        if (b.Warn is not null) { b.Warn->Release(); }
        if (b.Muted is not null) { b.Muted->Release(); }
        if (b.Text is not null) { b.Text->Release(); }
    }

    private void EnsureFormats(uint dpi, TabStripStyle style)
    {
        if (_cachedDpi == dpi && _cachedStyle == style && _titleFormat is not null) { return; }
        ReleaseFormats();
        float scale = dpi / (float)DpiScale.BaselineDpi;
        float textPt = style == TabStripStyle.Compact ? 11f : 12f;
        _titleFormat = CreateFormat("Segoe UI Variable Text", textPt * scale, DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_LEADING, withEllipsis: true);
        _iconFormat = CreateFormat("Segoe Fluent Icons", (style == TabStripStyle.Compact ? 9f : 10f) * scale, DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_CENTER, withEllipsis: false);
        _badgeFormat = CreateFormat("Segoe UI Variable Text", 9f * scale, DWRITE_TEXT_ALIGNMENT.DWRITE_TEXT_ALIGNMENT_CENTER, withEllipsis: false);
        _cachedDpi = dpi; _cachedStyle = style;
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
        fixed (char* family = fontFamily) fixed (char* locale = "en-US")
        { _dwriteFactory->CreateTextFormat(family, null, DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL, DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, fontSize, locale, &format); }
        if (format is null) { return null; }
        format->SetTextAlignment(align);
        format->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
        format->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
        if (withEllipsis)
        {
            IDWriteInlineObject* ellipsis = null;
            _dwriteFactory->CreateEllipsisTrimmingSign(format, &ellipsis);
            if (ellipsis is not null) { DWRITE_TRIMMING trim = new() { granularity = DWRITE_TRIMMING_GRANULARITY.DWRITE_TRIMMING_GRANULARITY_CHARACTER }; format->SetTrimming(&trim, ellipsis); ellipsis->Release(); }
        }
        return format;
    }
}
