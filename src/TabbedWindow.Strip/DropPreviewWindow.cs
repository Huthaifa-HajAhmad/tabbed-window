using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using Windows.Win32.UI.WindowsAndMessaging;
using TabbedWindow.Core;

namespace TabbedWindow.Strip;

/// <summary>
/// Click-through overlay that shows where a dragged window would land. It stands above the dragged
/// window, because that window covers the place where the new tab appears.
/// WS_EX_TRANSPARENT lets pointer hit tests pass straight through.
/// </summary>
public sealed unsafe class DropPreviewWindow : IDisposable
{
    private const string ClassName = "TabbedWindow.DropPreview";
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
    private readonly DropCuePainter _painter;
    private bool _disposed;

    public nint Hwnd => _hwnd;
    /// <summary>What the overlay shows now. Null means it is hidden.</summary>
    public DropCue? Current { get; private set; }

    public DropPreviewWindow(DispatcherQueueHost host)
    {
        _host = host;
        _painter = new DropCuePainter(host.DWriteFactory);
        EnsureClassRegistered();
        fixed (char* cls = ClassName)
        fixed (char* title = "Tabbed Window Drop Preview")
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

    /// <summary>The drag asks for this many times per second, so nothing is drawn again while the cue stays the same.</summary>
    public void Show(DropCue cue, nint aboveHwnd)
    {
        if (_disposed || cue == Current) { return; }
        bool wasHidden = Current is null;
        Current = cue;
        _theme.Refresh();
        PixelRect area = cue.Area;
        _root.Size = _contentVisual.Size = new Vector2(area.Width, area.Height);
        CompositionInterop.ResizeSurface(_surface, area.Width, area.Height);
        PInvoke.SetWindowPos((HWND)_hwnd, HWND.Null, area.Left, area.Top, area.Width, area.Height,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
        _ = StripWindowInterop.SetZOrderAbove(_hwnd, aboveHwnd);
        Draw(cue);
        if (!wasHidden) { return; }
        PInvoke.ShowWindow((HWND)_hwnd, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        FadeIn();
    }

    public void ApplyVisualOptions(StripVisualOptions options) => _theme.Apply(options);

    public void Hide()
    {
        if (_disposed || Current is null) { return; }
        Current = null;
        _root.StopAnimation(nameof(Visual.Opacity));
        _root.Opacity = 0f;
        PInvoke.ShowWindow((HWND)_hwnd, SHOW_WINDOW_CMD.SW_HIDE);
        // The picture is as big as the window below, so its memory is given back.
        CompositionInterop.ResizeSurface(_surface, 1, 1);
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
        _painter.Dispose();
        if (_hwnd != 0) { PInvoke.DestroyWindow((HWND)_hwnd); }
    }

    private void Draw(DropCue cue)
    {
        nint rawCtx = CompositionInterop.BeginSurfaceDraw(_surface, typeof(ID2D1DeviceContext).GUID, out System.Drawing.Point offset);
        if (rawCtx == 0) { CompositionInterop.EndSurfaceDraw(_surface); return; }
        ID2D1DeviceContext* ctx = (ID2D1DeviceContext*)rawCtx;
        try
        {
            ctx->SetDpi(DpiScale.BaselineDpi, DpiScale.BaselineDpi);
            D2D_MATRIX_3X2_F t = new() { Anonymous = { _11 = 1f, _22 = 1f, _31 = offset.X, _32 = offset.Y } };
            ctx->SetTransform(&t);
            D2D1_COLOR_F clear = new();
            ctx->Clear(&clear);
            _painter.Draw(ctx, cue, _theme);
        }
        finally
        {
            ctx->Release();
            CompositionInterop.EndSurfaceDraw(_surface);
        }
    }

    private void FadeIn()
    {
        if (!_theme.AreAnimationsEnabled) { _root.Opacity = 1f; return; }
        using ScalarKeyFrameAnimation fade = _host.Compositor.CreateScalarKeyFrameAnimation();
        fade.InsertKeyFrame(1f, 1f);
        fade.Duration = TimeSpan.FromMilliseconds(120);
        _root.StartAnimation(nameof(Visual.Opacity), fade);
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
