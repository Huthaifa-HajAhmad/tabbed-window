using Windows.UI;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using TabbedWindow.Core;

namespace TabbedWindow.Strip;

/// <summary>Draws a <see cref="DropCue"/> with Direct2D, the Windows library for shapes and text.</summary>
internal sealed unsafe class DropCuePainter(IDWriteFactory* factory) : IDisposable
{
    private const string Hint = "Release to group";
    private const int HintMinWidthDips = 150;
    private const byte WashAlpha = 26;

    private IDWriteTextFormat* _tabFormat, _hintFormat;
    private uint _formatDpi;

    public void Draw(ID2D1DeviceContext* ctx, DropCue cue, StripTheme theme)
    {
        if (!EnsureFormats(cue.Dpi)) { return; }
        ctx->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE.D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
        float scale = cue.Dpi / (float)DpiScale.BaselineDpi;
        if (cue.Kind == DropCueKind.Refused) { DrawRefusal(ctx, cue, theme, scale); return; }

        Color accent = theme.AccentBorder;
        D2D_RECT_F frame = Inset(ToLocal(cue.Area, cue), 1.5f * scale);
        Fill(ctx, frame, 8f * scale, StripTheme.ToD2D(Color.FromArgb(WashAlpha, accent.R, accent.G, accent.B)));
        if (cue.Kind == DropCueKind.NewGroup) { DrawFutureStrip(ctx, cue, theme, scale); }
        Outline(ctx, frame, 8f * scale, StripTheme.ToD2D(accent), 3f * scale);
        DrawTab(ctx, ToLocal(cue.NewTab, cue), cue.NewTabText, StripTheme.ToD2D(accent), StripTheme.ToD2D(theme.AccentText), scale);
    }

    public void Dispose() => ReleaseFormats();

    private void DrawFutureStrip(ID2D1DeviceContext* ctx, DropCue cue, StripTheme theme, float scale)
    {
        D2D_RECT_F strip = Inset(ToLocal(cue.Strip, cue), 1.5f * scale);
        Fill(ctx, strip, 8f * scale, StripTheme.ToD2D(theme.PanelColor));
        D2D_RECT_F newTab = ToLocal(cue.NewTab, cue);
        float pad = newTab.top - ToLocal(cue.Strip, cue).top;
        D2D_RECT_F first = newTab with { left = pad, right = newTab.left - pad };
        DrawTab(ctx, first, cue.FirstTabText, StripTheme.ToD2D(theme.SelectionFill), StripTheme.ToD2D(theme.SelectionText), scale);

        D2D_RECT_F hint = newTab with { left = newTab.right + (12f * scale), right = strip.right - (12f * scale) };
        if (hint.right - hint.left >= HintMinWidthDips * scale) { Text(ctx, hint, Hint, _hintFormat, StripTheme.ToD2D(theme.PanelHintText)); }
    }

    private void DrawRefusal(ID2D1DeviceContext* ctx, DropCue cue, StripTheme theme, float scale)
    {
        D2D_RECT_F bar = Inset(ToLocal(cue.Strip, cue), 1f * scale);
        Fill(ctx, bar, 8f * scale, theme.NoticeBg);
        Outline(ctx, bar, 8f * scale, StripTheme.WarningDot, 2f * scale);
        Text(ctx, Inset(bar, 12f * scale) with { top = bar.top, bottom = bar.bottom }, cue.NewTabText, _tabFormat, theme.NoticeText);
    }

    private void DrawTab(ID2D1DeviceContext* ctx, D2D_RECT_F tab, string title, D2D1_COLOR_F fill, D2D1_COLOR_F text, float scale)
    {
        Fill(ctx, tab, 6f * scale, fill);
        Text(ctx, tab with { left = tab.left + (10f * scale), right = tab.right - (10f * scale) }, title, _tabFormat, text);
    }

    private static D2D_RECT_F ToLocal(PixelRect rect, DropCue cue) => new()
    {
        left = rect.Left - cue.Area.Left, top = rect.Top - cue.Area.Top, right = rect.Right - cue.Area.Left, bottom = rect.Bottom - cue.Area.Top
    };

    private static D2D_RECT_F Inset(D2D_RECT_F r, float by) => new() { left = r.left + by, top = r.top + by, right = r.right - by, bottom = r.bottom - by };

    private static void Fill(ID2D1DeviceContext* ctx, D2D_RECT_F rect, float radius, D2D1_COLOR_F color)
    {
        ID2D1SolidColorBrush* brush = null;
        ctx->CreateSolidColorBrush(&color, null, &brush);
        if (brush is null) { return; } // The graphics card can be out of reach for a moment.
        D2D1_ROUNDED_RECT shape = new() { rect = rect, radiusX = radius, radiusY = radius };
        ctx->FillRoundedRectangle(&shape, (ID2D1Brush*)brush);
        brush->Release();
    }

    private static void Outline(ID2D1DeviceContext* ctx, D2D_RECT_F rect, float radius, D2D1_COLOR_F color, float width)
    {
        ID2D1SolidColorBrush* brush = null;
        ctx->CreateSolidColorBrush(&color, null, &brush);
        if (brush is null) { return; } // The graphics card can be out of reach for a moment.
        D2D1_ROUNDED_RECT shape = new() { rect = rect, radiusX = radius, radiusY = radius };
        ctx->DrawRoundedRectangle(&shape, (ID2D1Brush*)brush, width, null);
        brush->Release();
    }

    private static void Text(ID2D1DeviceContext* ctx, D2D_RECT_F rect, string text, IDWriteTextFormat* format, D2D1_COLOR_F color)
    {
        if (rect.right <= rect.left) { return; }
        ID2D1SolidColorBrush* brush = null;
        ctx->CreateSolidColorBrush(&color, null, &brush);
        if (brush is null) { return; } // The graphics card can be out of reach for a moment.
        fixed (char* p = text)
        {
            ctx->DrawText(p, (uint)text.Length, format, &rect, (ID2D1Brush*)brush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_CLIP, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
        }

        brush->Release();
    }

    private bool EnsureFormats(uint dpi)
    {
        if (_formatDpi == dpi && _tabFormat is not null && _hintFormat is not null) { return true; }
        ReleaseFormats();
        float size = 13f * dpi / DpiScale.BaselineDpi;
        _tabFormat = StripTextFormats.Create(factory, "Segoe UI Variable Text", size, DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_SEMI_BOLD, isTitle: true);
        _hintFormat = StripTextFormats.Create(factory, "Segoe UI Variable Text", size, DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_NORMAL, isTitle: true);
        _formatDpi = dpi;
        return _tabFormat is not null && _hintFormat is not null;
    }

    private void ReleaseFormats()
    {
        if (_tabFormat is not null) { _tabFormat->Release(); _tabFormat = null; }
        if (_hintFormat is not null) { _hintFormat->Release(); _hintFormat = null; }
    }
}
