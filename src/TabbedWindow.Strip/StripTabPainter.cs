using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using TabbedWindow.Core;

namespace TabbedWindow.Strip;

internal readonly record struct StripPaintState(
    StripMetrics Metrics,
    OverflowLayoutResult Overflow,
    int HoveredTab,
    bool HoveredClose,
    bool HoveredOverflow,
    int? InsertIndex,
    string? Notice);

/// <summary>
/// Paints the strip outline, app icons, titles, accent marks, separators, close and overflow
/// buttons, the insertion marker and short notices. Tab backgrounds are separate visuals,
/// see <see cref="StripPillVisuals"/>.
/// </summary>
internal sealed unsafe class StripTabPainter(IDWriteFactory* dwriteFactory) : IDisposable
{
    private const string CloseGlyph = "\uE8BB";
    private const string WindowGlyph = "\uE737";
    private const string ChevronDownGlyph = "\uE70D";

    private struct PaintBrushes
    {
        public ID2D1SolidColorBrush* Text, Muted, Warn, CloseHover, Accent, Divider, Outline, FloatingTab;
        public readonly bool IsComplete => Text is not null && Muted is not null && Warn is not null
            && CloseHover is not null && Accent is not null && Divider is not null && Outline is not null && FloatingTab is not null;
    }

    private readonly StripTextFormats _formats = new(dwriteFactory);

    public void DrawStrip(ID2D1DeviceContext* ctx, TabStripViewModel model, StripTheme theme, StripIconCache icons, StripPaintState state)
    {
        if (!_formats.Ensure(state.Metrics)) { return; }
        PaintBrushes brushes = CreateBrushes(ctx, theme);
        try
        {
            if (!brushes.IsComplete) { return; }
            ctx->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE.D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
            if (state.Metrics.Style == TabStripStyle.Floating) { DrawFloatingTabs(ctx, model, state, brushes); }
            else { DrawOutline(ctx, state.Metrics, brushes); }
            DrawPinnedTabs(ctx, model, theme, icons, state, brushes);
            DrawPinnedDivider(ctx, state, brushes);
            DrawUnpinnedTabs(ctx, model, theme, icons, state, brushes);
            DrawOverlays(ctx, theme, state, brushes);
        }
        finally { ReleaseBrushes(brushes); }
    }

    public void Dispose() => _formats.Dispose();

    private static void DrawOutline(ID2D1DeviceContext* ctx, StripMetrics m, PaintBrushes b)
    {
        // The strip outline continues below the surface when the strip touches its window, so no line separates them.
        float hiddenHeight = m.HasGap ? 0f : m.StripRadius + 2f;
        D2D1_ROUNDED_RECT outline = Rounded(new() { left = 0.5f, top = 0.5f, right = m.WidthPx - 0.5f, bottom = m.HeightPx - 0.5f + hiddenHeight }, m.StripRadius);
        ctx->DrawRoundedRectangle(&outline, (ID2D1Brush*)b.Outline, 1f, null);
    }

    // The active tab already has its own background visual below this drawing.
    private static void DrawFloatingTabs(ID2D1DeviceContext* ctx, TabStripViewModel model, StripPaintState state, PaintBrushes b)
    {
        for (int i = 0; i < model.Items.Count; i++)
        {
            PixelRect tab = StripLayout.GetVisibleTabRectPixels(i, state.Overflow, state.Metrics);
            if (!model.Items[i].IsActive && !tab.IsEmpty) { DrawCard(ctx, tab, state.HoveredTab == i, state.Metrics, b); }
        }

        if (state.Overflow.ShowOverflowButton) { DrawCard(ctx, StripLayout.GetOverflowButtonRectPixels(state.Overflow, state.Metrics), false, state.Metrics, b); }
    }

    private static void DrawCard(ID2D1DeviceContext* ctx, PixelRect rect, bool isHovered, StripMetrics m, PaintBrushes b)
    {
        D2D_RECT_F edge = new() { left = rect.Left + 0.5f, top = rect.Top + 0.5f, right = rect.Right - 0.5f, bottom = rect.Bottom - 0.5f };
        D2D1_ROUNDED_RECT card = Rounded(edge, m.TabRadius);
        ctx->FillRoundedRectangle(&card, (ID2D1Brush*)b.FloatingTab);
        if (isHovered) { ctx->FillRoundedRectangle(&card, (ID2D1Brush*)b.CloseHover); }
        ctx->DrawRoundedRectangle(&card, (ID2D1Brush*)b.Outline, 1f, null);
    }

    private void DrawPinnedTabs(ID2D1DeviceContext* ctx, TabStripViewModel model, StripTheme theme, StripIconCache icons, StripPaintState state, PaintBrushes b)
    {
        for (int i = 0; i < state.Overflow.PinnedVisibleCount && i < model.Items.Count; i++)
        {
            TabStripItem item = model.Items[i];
            PixelRect tab = StripLayout.GetVisibleTabRectPixels(i, state.Overflow, state.Metrics);
            float size = state.Metrics.IconSize;
            D2D_RECT_F iconRect = IconRect(tab.Left + ((tab.Width - size) * 0.5f), tab, size);
            DrawIcon(ctx, item, icons, iconRect, TextBrush(item, state.HoveredTab == i, theme, b), b, state.Metrics.Scale);
            DrawTabAccentBar(ctx, item, theme, tab, isPinned: true, state.Metrics.Scale);
        }
    }

    private static void DrawPinnedDivider(ID2D1DeviceContext* ctx, StripPaintState state, PaintBrushes b)
    {
        if (StripLayout.GetPinnedDividerXPixels(state.Overflow, state.Metrics) is { } x) { DrawSeparator(ctx, x, state.Metrics, b); }
    }

    private void DrawUnpinnedTabs(ID2D1DeviceContext* ctx, TabStripViewModel model, StripTheme theme, StripIconCache icons, StripPaintState state, PaintBrushes b)
    {
        for (int slot = 0; slot < state.Overflow.VisibleCount; slot++)
        {
            int index = state.Overflow.VisibleStart + slot;
            if (index < 0 || index >= model.Items.Count) { continue; }
            PixelRect tab = StripLayout.GetVisibleTabRectPixels(index, state.Overflow, state.Metrics);
            DrawSingleTab(ctx, model.Items[index], theme, icons, tab, state, state.HoveredTab == index, b);
            bool isLast = slot == state.Overflow.VisibleCount - 1;
            if (!isLast && state.Metrics.Style != TabStripStyle.Floating && NeedsSeparator(model, index, state.HoveredTab)) { DrawSeparator(ctx, tab.Right + (state.Metrics.Gap * 0.5f), state.Metrics, b); }
        }
    }

    // Flat inactive tabs need a line between them. The active and hovered tabs already have a visible edge.
    private static bool NeedsSeparator(TabStripViewModel model, int left, int hoveredTab) =>
        left + 1 < model.Items.Count
        && !model.Items[left].IsActive && !model.Items[left + 1].IsActive
        && hoveredTab != left && hoveredTab != left + 1;

    private static void DrawSeparator(ID2D1DeviceContext* ctx, float x, StripMetrics m, PaintBrushes b)
    {
        float inset = m.HeightPx * 0.3f;
        D2D_RECT_F bar = new() { left = x - (0.5f * m.Scale), top = inset, right = x + (0.5f * m.Scale), bottom = m.HeightPx - inset };
        ctx->FillRectangle(&bar, (ID2D1Brush*)b.Divider);
    }

    private void DrawSingleTab(
        ID2D1DeviceContext* ctx, TabStripItem item, StripTheme theme, StripIconCache icons,
        PixelRect tab, StripPaintState state, bool isHovered, PaintBrushes b)
    {
        StripMetrics m = state.Metrics;
        DrawTabAccentBar(ctx, item, theme, tab, isPinned: false, m.Scale);
        ID2D1Brush* foreground = TextBrush(item, isHovered, theme, b);
        float textLeft = tab.Left + ((string.IsNullOrEmpty(item.AccentColorHex) ? 10f : 12f) * m.Scale);
        // The "not responding" dot sits on the icon, so a frozen app always shows its icon.
        if (m.Look.ShowIcons || item.IsUnresponsive)
        {
            D2D_RECT_F iconRect = IconRect(textLeft, tab, m.IconSize);
            DrawIcon(ctx, item, icons, iconRect, foreground, b, m.Scale);
            textLeft = iconRect.right + (8f * m.Scale);
        }

        PixelRect close = StripLayout.GetCloseRectPixels(tab, m);
        bool showClose = ShowsCloseButton(m.Look.CloseButton, item.IsActive, isHovered);
        float textRight = showClose ? close.Left - (2f * m.Scale) : tab.Right - (8f * m.Scale);
        if (!string.IsNullOrWhiteSpace(item.AutoGroupedRuleName)) { textRight = DrawRuleDot(ctx, tab, textRight, b, m.Scale); }

        D2D_RECT_F layout = new() { left = textLeft, top = tab.Top, right = Math.Max(textLeft, textRight), bottom = tab.Bottom };
        DrawString(ctx, string.IsNullOrWhiteSpace(item.Title) ? "Window" : item.Title, item.IsActive ? _formats.ActiveTitle : _formats.Title, layout, foreground);
        if (showClose) { DrawCloseButton(ctx, close, isHovered && state.HoveredClose, foreground, b, m.Scale); }
    }

    private static bool ShowsCloseButton(CloseButtonVisibility setting, bool isActive, bool isHovered) => setting switch
    {
        CloseButtonVisibility.Always => true,
        CloseButtonVisibility.HoveredOnly => isHovered,
        _ => isActive || isHovered
    };

    private static float DrawRuleDot(ID2D1DeviceContext* ctx, PixelRect tab, float right, PaintBrushes b, float scale)
    {
        D2D1_ELLIPSE dot = new() { point = new() { x = right - (5f * scale), y = tab.Top + (tab.Height * 0.5f) }, radiusX = 2.5f * scale, radiusY = 2.5f * scale };
        ctx->FillEllipse(&dot, (ID2D1Brush*)b.Accent);
        return right - (10f * scale);
    }

    private static void DrawTabAccentBar(ID2D1DeviceContext* ctx, TabStripItem item, StripTheme theme, PixelRect tab, bool isPinned, float scale)
    {
        if (theme.IsHighContrast || StripTheme.TryToD2DColor(item.AccentColorHex) is not { } color) { return; }
        ID2D1SolidColorBrush* brush = null;
        ctx->CreateSolidColorBrush(&color, null, &brush);
        if (brush is null) { return; }
        D2D1_ROUNDED_RECT bar = Rounded(isPinned
            ? new() { left = tab.Left + (9f * scale), top = tab.Bottom - (4f * scale), right = tab.Right - (9f * scale), bottom = tab.Bottom - (1f * scale) }
            : new() { left = tab.Left + (4f * scale), top = tab.Top + (8f * scale), right = tab.Left + (7f * scale), bottom = tab.Bottom - (8f * scale) }, 1.5f * scale);
        ctx->FillRoundedRectangle(&bar, (ID2D1Brush*)brush);
        brush->Release();
    }

    private void DrawIcon(ID2D1DeviceContext* ctx, TabStripItem item, StripIconCache icons, D2D_RECT_F rect, ID2D1Brush* foreground, PaintBrushes b, float scale)
    {
        ID2D1Bitmap* bitmap = icons.GetBitmap(ctx, item.IconKey);
        if (bitmap is not null) { ctx->DrawBitmap(bitmap, &rect, 1f, D2D1_BITMAP_INTERPOLATION_MODE.D2D1_BITMAP_INTERPOLATION_MODE_LINEAR, null); }
        else { DrawString(ctx, WindowGlyph, _formats.Icon, rect, foreground); }

        if (!item.IsUnresponsive) { return; }
        D2D1_ELLIPSE dot = new() { point = new() { x = rect.right - (1f * scale), y = rect.bottom - (1f * scale) }, radiusX = 3f * scale, radiusY = 3f * scale };
        ctx->FillEllipse(&dot, (ID2D1Brush*)b.Warn);
    }

    private void DrawOverlays(ID2D1DeviceContext* ctx, StripTheme theme, StripPaintState state, PaintBrushes b)
    {
        StripMetrics m = state.Metrics;
        if (state.Overflow.ShowOverflowButton) { DrawOverflowButton(ctx, StripLayout.GetOverflowButtonRectPixels(state.Overflow, m), state, b); }
        if (state.InsertIndex is { } index)
        {
            float x = StripLayout.GetInsertLineXPixels(index, state.Overflow, m);
            D2D1_ROUNDED_RECT bar = Rounded(new() { left = x - (1.5f * m.Scale), top = 5f * m.Scale, right = x + (1.5f * m.Scale), bottom = m.HeightPx - (5f * m.Scale) }, 1.5f * m.Scale);
            ctx->FillRoundedRectangle(&bar, (ID2D1Brush*)b.Accent);
        }

        if (!string.IsNullOrEmpty(state.Notice)) { DrawNotice(ctx, theme, state.Notice, m); }
    }

    private void DrawCloseButton(ID2D1DeviceContext* ctx, PixelRect close, bool isHot, ID2D1Brush* foreground, PaintBrushes b, float scale)
    {
        D2D1_ROUNDED_RECT box = Rounded(ToRectF(close), 4f * scale);
        if (isHot) { ctx->FillRoundedRectangle(&box, (ID2D1Brush*)b.CloseHover); }
        DrawString(ctx, CloseGlyph, _formats.Icon, box.rect, isHot ? (ID2D1Brush*)b.Text : foreground);
    }

    private void DrawOverflowButton(ID2D1DeviceContext* ctx, PixelRect button, StripPaintState state, PaintBrushes b)
    {
        D2D1_ROUNDED_RECT box = Rounded(ToRectF(button), 4f * state.Metrics.Scale);
        if (state.HoveredOverflow) { ctx->FillRoundedRectangle(&box, (ID2D1Brush*)b.CloseHover); }
        ID2D1Brush* foreground = state.HoveredOverflow ? (ID2D1Brush*)b.Text : (ID2D1Brush*)b.Muted;
        D2D_RECT_F count = box.rect with { bottom = button.Top + (button.Height * 0.58f) };
        D2D_RECT_F chevron = box.rect with { top = button.Top + (button.Height * 0.46f) };
        DrawString(ctx, $"+{state.Overflow.HiddenCount}", _formats.Badge, count, foreground);
        DrawString(ctx, ChevronDownGlyph, _formats.Icon, chevron, foreground);
    }

    private void DrawNotice(ID2D1DeviceContext* ctx, StripTheme theme, string text, StripMetrics m)
    {
        D2D1_COLOR_F background = theme.NoticeBg, foreground = theme.NoticeText;
        ID2D1SolidColorBrush* backgroundBrush = null, foregroundBrush = null;
        ctx->CreateSolidColorBrush(&background, null, &backgroundBrush);
        ctx->CreateSolidColorBrush(&foreground, null, &foregroundBrush);
        if (backgroundBrush is not null && foregroundBrush is not null)
        {
            float width = Math.Min(m.WidthPx - (16f * m.Scale), Math.Max(140f * m.Scale, (text.Length * 6.8f * m.Scale) + (20f * m.Scale)));
            float right = m.WidthPx - (8f * m.Scale), left = Math.Max(8f * m.Scale, right - width);
            D2D1_ROUNDED_RECT pill = Rounded(new() { left = left, top = 5f * m.Scale, right = right, bottom = m.HeightPx - (5f * m.Scale) }, 6f * m.Scale);
            ctx->FillRoundedRectangle(&pill, (ID2D1Brush*)backgroundBrush);
            DrawString(ctx, text, _formats.Title, pill.rect with { left = left + (10f * m.Scale), right = right - (10f * m.Scale) }, (ID2D1Brush*)foregroundBrush);
        }

        if (foregroundBrush is not null) { foregroundBrush->Release(); }
        if (backgroundBrush is not null) { backgroundBrush->Release(); }
    }

    // High Contrast paints the hovered tab with the system highlight color, so its text must change too.
    private static ID2D1Brush* TextBrush(TabStripItem item, bool isHovered, StripTheme theme, PaintBrushes b) =>
        item.IsActive || (isHovered && theme.IsHighContrast) ? (ID2D1Brush*)b.Text : (ID2D1Brush*)b.Muted;

    private static void DrawString(ID2D1DeviceContext* ctx, string text, IDWriteTextFormat* format, D2D_RECT_F rect, ID2D1Brush* brush)
    {
        fixed (char* chars = text)
        {
            ctx->DrawText(chars, (uint)text.Length, format, &rect, brush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_CLIP, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
        }
    }

    private static D2D_RECT_F IconRect(float left, PixelRect tab, float size)
    {
        float top = MathF.Round(tab.Top + ((tab.Height - size) * 0.5f));
        left = MathF.Round(left);
        return new() { left = left, top = top, right = left + size, bottom = top + size };
    }

    private static D2D_RECT_F ToRectF(PixelRect r) => new() { left = r.Left, top = r.Top, right = r.Right, bottom = r.Bottom };

    private static D2D1_ROUNDED_RECT Rounded(D2D_RECT_F rect, float radius) => new() { rect = rect, radiusX = radius, radiusY = radius };

    private static PaintBrushes CreateBrushes(ID2D1DeviceContext* ctx, StripTheme theme)
    {
        D2D1_COLOR_F text = theme.ActiveText, muted = theme.MutedText, warn = StripTheme.WarningDot, hover = theme.CloseHoverFill;
        D2D1_COLOR_F accent = theme.AccentColorF, divider = theme.DividerColorF, outline = theme.OutlineColorF, floatingTab = theme.FloatingTabColorF;
        PaintBrushes b = default;
        ctx->CreateSolidColorBrush(&text, null, &b.Text);
        ctx->CreateSolidColorBrush(&muted, null, &b.Muted);
        ctx->CreateSolidColorBrush(&warn, null, &b.Warn);
        ctx->CreateSolidColorBrush(&hover, null, &b.CloseHover);
        ctx->CreateSolidColorBrush(&accent, null, &b.Accent);
        ctx->CreateSolidColorBrush(&divider, null, &b.Divider);
        ctx->CreateSolidColorBrush(&outline, null, &b.Outline);
        ctx->CreateSolidColorBrush(&floatingTab, null, &b.FloatingTab);
        return b;
    }

    private static void ReleaseBrushes(PaintBrushes b)
    {
        if (b.FloatingTab is not null) { b.FloatingTab->Release(); }
        if (b.Outline is not null) { b.Outline->Release(); }
        if (b.Divider is not null) { b.Divider->Release(); }
        if (b.Accent is not null) { b.Accent->Release(); }
        if (b.CloseHover is not null) { b.CloseHover->Release(); }
        if (b.Warn is not null) { b.Warn->Release(); }
        if (b.Muted is not null) { b.Muted->Release(); }
        if (b.Text is not null) { b.Text->Release(); }
    }
}
