using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.Graphics.DirectWrite;
using Windows.Win32.UI.WindowsAndMessaging;
using WindowsTabber.Core;

namespace WindowsTabber.Strip;

/// <summary>
/// Non-activating, click-through ghost strip preview shown while Ctrl+dragging a window
/// onto another window's top edge. WS_EX_TRANSPARENT lets pointer hit tests pass straight through.
/// </summary>
public sealed unsafe class DropPreviewWindow : IDisposable
{
    private const string ClassName = "WindowsTabber.DropPreview";
    private const uint WmEraseBkgnd = 0x0014, WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;

    private static bool s_classRegistered;

    private readonly DispatcherQueueHost _host;
    private readonly nint _hwnd;
    private readonly DesktopWindowTarget _target;
    private readonly ContainerVisual _root;
    private readonly CompositionDrawingSurface _surface;
    private readonly CompositionSurfaceBrush _surfaceBrush;
    private readonly SpriteVisual _contentVisual;
    private readonly StripTheme _theme = new();
    private IDWriteTextFormat* _textFormat;
    private uint _cachedDpi;
    private int _widthPx = 1, _heightPx = 36;
    private bool _visible;
    private bool _disposed;

    public nint Hwnd => _hwnd;
    public bool IsVisible => _visible;

    public DropPreviewWindow(DispatcherQueueHost host)
    {
        _host = host;
        EnsureClassRegistered();
        fixed (char* cls = ClassName)
        fixed (char* title = "Windows Tabber Drop Preview")
        {
            HWND hwnd = PInvoke.CreateWindowEx(
                WINDOW_EX_STYLE.WS_EX_NOACTIVATE | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_TRANSPARENT | WINDOW_EX_STYLE.WS_EX_NOREDIRECTIONBITMAP,
                cls, title, WINDOW_STYLE.WS_POPUP, 0, 0, 1, 36, HWND.Null, HMENU.Null, PInvoke.GetModuleHandle((PCWSTR)null), null);
            _hwnd = hwnd.IsNull ? throw new InvalidOperationException("Failed to create drop preview window.") : (nint)hwnd.Value;
        }

        try
        {
            Compositor compositor = host.Compositor;
            _target = CompositionInterop.CreateDesktopWindowTarget(compositor, _hwnd, isTopmost: false);
            _root = compositor.CreateContainerVisual();
            _root.Opacity = 0f;
            _target.Root = _root;

            _surface = CompositionInterop.CreateDrawingSurface(host.GraphicsDevice, 1, 36);
            _surfaceBrush = compositor.CreateSurfaceBrush(_surface);
            _contentVisual = compositor.CreateSpriteVisual();
            _contentVisual.Brush = _surfaceBrush;
            _root.Children.InsertAtTop(_contentVisual);
        }
        catch { Dispose(); throw; }
    }

    public void Show(PixelRect bounds, uint dpi, string label, bool isRefused, nint aboveHwnd)
    {
        if (_disposed) { return; }
        _theme.Refresh();
        _widthPx = Math.Max(1, bounds.Width);
        _heightPx = Math.Max(1, bounds.Height);
        Vector2 size = new(_widthPx, _heightPx);
        _root.Size = size;
        _contentVisual.Size = size;
        CompositionInterop.ResizeSurface(_surface, _widthPx, _heightPx);

        PInvoke.SetWindowPos((HWND)_hwnd, HWND.Null, bounds.Left, bounds.Top, _widthPx, _heightPx,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
        if (aboveHwnd != 0) { StripWindowInterop.SetZOrderAbove(_hwnd, aboveHwnd); }

        DrawPreview(label, isRefused, dpi == 0 ? DpiScale.BaselineDpi : dpi);
        PInvoke.ShowWindow((HWND)_hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        _visible = true;
        AnimateOpacity(1f, _theme.AreAnimationsEnabled ? 120 : 0);
    }

    public void Hide()
    {
        if (_disposed || !_visible) { return; }
        _visible = false;
        _root.StopAnimation(nameof(Visual.Opacity));
        _root.Opacity = 0f;
        PInvoke.ShowWindow((HWND)_hwnd, SHOW_WINDOW_CMD.SW_HIDE);
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        if (_target is not null) { _target.Root = null; }
        _root?.Children.RemoveAll();
        if (_contentVisual is not null) { _contentVisual.Brush = null; }
        _surfaceBrush?.Dispose();
        _surface?.Dispose();
        _contentVisual?.Dispose();
        _root?.Dispose();
        _target?.Dispose();
        if (_textFormat is not null) { _textFormat->Release(); _textFormat = null; }
        if (_hwnd != 0) { PInvoke.DestroyWindow((HWND)_hwnd); }
    }

    private void DrawPreview(string label, bool isRefused, uint dpi)
    {
        EnsureFormat(dpi);
        if (_textFormat is null) { return; }
        nint rawCtx = CompositionInterop.BeginSurfaceDraw(_surface, typeof(ID2D1DeviceContext).GUID, out System.Drawing.Point offset);
        if (rawCtx == 0) { CompositionInterop.EndSurfaceDraw(_surface); return; }

        ID2D1DeviceContext* ctx = (ID2D1DeviceContext*)rawCtx;
        float scale = dpi / (float)DpiScale.BaselineDpi;
        D2D1_COLOR_F bg = isRefused ? _theme.NoticeBg : new() { r = _theme.TintColor(190).R / 255f, g = _theme.TintColor(190).G / 255f, b = _theme.TintColor(190).B / 255f, a = _theme.IsHighContrast ? 1f : 0.80f };
        D2D1_COLOR_F border = isRefused ? StripTheme.WarningDot : _theme.AccentColorF;
        D2D1_COLOR_F fg = isRefused ? _theme.NoticeText : (_theme.IsHighContrast ? _theme.MutedText : _theme.ActiveText);
        ID2D1SolidColorBrush* bgBrush = null, borderBrush = null, fgBrush = null;

        try
        {
            ctx->SetDpi(DpiScale.BaselineDpi, DpiScale.BaselineDpi);
            D2D_MATRIX_3X2_F t = new() { Anonymous = { _11 = 1f, _22 = 1f, _31 = offset.X, _32 = offset.Y } };
            ctx->SetTransform(&t);
            D2D1_COLOR_F clear = new();
            ctx->Clear(&clear);
            ctx->CreateSolidColorBrush(&bg, null, &bgBrush);
            ctx->CreateSolidColorBrush(&border, null, &borderBrush);
            ctx->CreateSolidColorBrush(&fg, null, &fgBrush);
            if (bgBrush is null || borderBrush is null || fgBrush is null) { return; }

            D2D1_ROUNDED_RECT outer = new() { rect = new() { left = 0.5f, top = 0.5f, right = _widthPx - 0.5f, bottom = _heightPx - 0.5f }, radiusX = 6f * scale, radiusY = 6f * scale };
            ctx->FillRoundedRectangle(&outer, (ID2D1Brush*)bgBrush);
            ctx->DrawRoundedRectangle(&outer, (ID2D1Brush*)borderBrush, 1.5f * scale, null);
            ctx->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE.D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);

            D2D_RECT_F tr = new() { left = 12f * scale, top = 0f, right = Math.Max(12f * scale, _widthPx - (12f * scale)), bottom = _heightPx };
            fixed (char* pText = label)
            {
                ctx->DrawText(pText, (uint)label.Length, _textFormat, &tr, (ID2D1Brush*)fgBrush, D2D1_DRAW_TEXT_OPTIONS.D2D1_DRAW_TEXT_OPTIONS_CLIP, DWRITE_MEASURING_MODE.DWRITE_MEASURING_MODE_NATURAL);
            }
        }
        finally
        {
            if (fgBrush is not null) { fgBrush->Release(); }
            if (borderBrush is not null) { borderBrush->Release(); }
            if (bgBrush is not null) { bgBrush->Release(); }
            ctx->Release();
            CompositionInterop.EndSurfaceDraw(_surface);
        }
    }

    private void AnimateOpacity(float target, int ms)
    {
        if (ms <= 0) { _root.StopAnimation(nameof(Visual.Opacity)); _root.Opacity = target; return; }
        using ScalarKeyFrameAnimation anim = _host.Compositor.CreateScalarKeyFrameAnimation();
        anim.InsertKeyFrame(1f, target);
        anim.Duration = TimeSpan.FromMilliseconds(ms);
        _root.StartAnimation(nameof(Visual.Opacity), anim);
    }

    private void EnsureFormat(uint dpi)
    {
        if (_cachedDpi == dpi && _textFormat is not null) { return; }
        if (_textFormat is not null) { _textFormat->Release(); _textFormat = null; }
        float scale = dpi / (float)DpiScale.BaselineDpi;
        IDWriteTextFormat* fmt = null;
        fixed (char* family = "Segoe UI Variable Text")
        fixed (char* locale = "en-US")
        {
            _host.DWriteFactory->CreateTextFormat(family, null, DWRITE_FONT_WEIGHT.DWRITE_FONT_WEIGHT_SEMI_BOLD, DWRITE_FONT_STYLE.DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH.DWRITE_FONT_STRETCH_NORMAL, 12f * scale, locale, &fmt);
        }
        if (fmt is not null)
        {
            fmt->SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT.DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
            fmt->SetWordWrapping(DWRITE_WORD_WRAPPING.DWRITE_WORD_WRAPPING_NO_WRAP);
        }
        _textFormat = fmt;
        _cachedDpi = dpi;
    }

    private static void EnsureClassRegistered()
    {
        if (s_classRegistered) { return; }
        fixed (char* name = ClassName)
        {
            WNDCLASSEXW cls = new() { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &WndProc, hInstance = PInvoke.GetModuleHandle((PCWSTR)null), lpszClassName = name };
            if (PInvoke.RegisterClassEx(&cls) == 0) { throw new InvalidOperationException("Failed to register drop preview class."); }
        }
        s_classRegistered = true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT WndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        try
        {
            return msg switch
            {
                WmMouseActivate => (LRESULT)MaNoActivate,
                WmEraseBkgnd => (LRESULT)1,
                _ => PInvoke.DefWindowProc(hwnd, msg, wParam, lParam)
            };
        }
        catch { return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam); }
    }
}
