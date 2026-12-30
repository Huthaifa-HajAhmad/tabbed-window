using System.Numerics;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using TabbedWindow.Core;

namespace TabbedWindow.Strip;

/// <summary>
/// Renders a single group's tab strip onto a Windows.UI.Composition visual tree:
/// backdrop -> tint -> hover pill -> active pill -> DirectWrite text/icons surface.
/// </summary>
internal sealed unsafe class CompositionStripRenderer : IDisposable
{
    private readonly DispatcherQueueHost _host;
    private readonly DesktopWindowTarget _target;
    private readonly ContainerVisual _root;
    private readonly SpriteVisual _backdropVisual;
    private readonly SpriteVisual _tintVisual;
    private readonly StripPillVisuals _pills;
    private readonly SpriteVisual _contentVisual;
    private readonly CompositionDrawingSurface _surface;
    private readonly CompositionSurfaceBrush _surfaceBrush;
    private readonly StripBackdropController _backdrop = new();
    private readonly StripTheme _theme = new();
    private readonly StripIconCache _iconCache = new();
    private readonly StripTabPainter _painter;
    private readonly RectangleClip _outerClip, _backgroundClip;
    private readonly ContainerVisual _background;

    private TabStripViewModel? _viewModel;
    private OverflowLayoutResult _overflow;
    private int _widthPx = 1, _heightPx = 36;
    private uint _dpi = DpiScale.BaselineDpi;
    private int _scrollOffset;
    private int _hoveredTab = -1;
    private long _hoveredTabSinceTickMs;
    private bool _hoveredClose, _hoveredOverflow;
    private int? _dropInsertIndex;
    private int? _reorderInsertIndex;
    private string? _noticeText;
    private long _noticeExpiresTickMs;
    private bool _disposed;

    public BackdropTier ActiveBackdropTier => _backdrop.ActiveTier;
    public OverflowLayoutResult CurrentOverflow => _overflow;
    public Windows.UI.Color OutlineColor => _theme.OutlineColor;
    public RgbColor? TitleBarColor { get => _theme.TitleBarColor; set => _theme.TitleBarColor = value; }
    public Windows.UI.Color BackdropTint => _theme.TintColor(_theme.GetTintAlpha(_backdrop.ActiveTier));

    public StripMetrics Metrics =>
        new(_widthPx, _heightPx, _dpi, _theme.TabStyle, _theme.Look, _theme.Options.StripGapDips > 0);

    public CompositionStripRenderer(DispatcherQueueHost host, nint hwnd)
    {
        _host = host;
        _painter = new StripTabPainter(host.DWriteFactory);
        try
        {
            Compositor compositor = host.Compositor;
            _target = CompositionInterop.CreateDesktopWindowTarget(compositor, hwnd, isTopmost: false);
            _root = compositor.CreateContainerVisual();
            _target.Root = _root;
            _outerClip = compositor.CreateRectangleClip();
            _root.Clip = _outerClip;
            _root.BorderMode = CompositionBorderMode.Soft;

            // The background leaves out the outer pixel, because the outline there is half transparent.
            _background = compositor.CreateContainerVisual();
            _background.Clip = _backgroundClip = compositor.CreateRectangleClip();
            _root.Children.InsertAtTop(_background);
            _backdropVisual = compositor.CreateSpriteVisual();
            _background.Children.InsertAtTop(_backdropVisual);
            _tintVisual = compositor.CreateSpriteVisual();
            _background.Children.InsertAtTop(_tintVisual);

            _pills = new StripPillVisuals(compositor);
            _root.Children.InsertAtTop(_pills.HoverVisual);
            _root.Children.InsertAtTop(_pills.ActiveVisual);
            _root.Children.InsertAtTop(_pills.UnderlineVisual);

            _surface = CompositionInterop.CreateDrawingSurface(host.GraphicsDevice, 1, 36);
            _surfaceBrush = compositor.CreateSurfaceBrush(_surface);
            _surfaceBrush.HorizontalAlignmentRatio = 0f;
            _surfaceBrush.VerticalAlignmentRatio = 0f;

            _contentVisual = compositor.CreateSpriteVisual();
            _contentVisual.Brush = _surfaceBrush;
            _root.Children.InsertAtTop(_contentVisual);

            _pills.ApplyTheme(_theme);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public BackdropResult ApplyVisualOptions(nint hwnd, StripVisualOptions options)
    {
        _theme.Apply(options);
        BackdropResult result = ApplyBackdrop(hwnd, options.BackdropTier);
        UpdateOuterShape();
        RecomputeOverflow();
        UpdatePills(animate: false);
        Redraw();
        return result;
    }

    public BackdropResult ApplyBackdrop(nint hwnd, BackdropTier tier)
    {
        _theme.Refresh();
        BackdropResult result = _backdrop.Apply(hwnd, _host.Compositor, _backdropVisual, _tintVisual, _theme, tier);
        _pills.ApplyTheme(_theme, GetActiveAccentHex());
        Redraw();
        return result;
    }

    public (WindowIdentity Identity, PixelRect TabScreenRect)? GetHoveredInactiveTabForPreview(nint hwnd, long minDwellMs)
    {
        if (_viewModel is null || _hoveredTab < 0 || _hoveredTab >= _viewModel.Items.Count) { return null; }
        TabStripItem item = _viewModel.Items[_hoveredTab];
        if (item.IsActive || Environment.TickCount64 - _hoveredTabSinceTickMs < minDwellMs) { return null; }
        PixelRect rect = StripLayout.GetVisibleTabRectPixels(_hoveredTab, _overflow, Metrics);
        return rect.IsEmpty ? null : (item.Identity, StripWindowInterop.ToScreenRect(hwnd, rect));
    }

    public void CancelHoverPreview() => _hoveredTabSinceTickMs = Environment.TickCount64 + 60_000;

    public int ComputeDropInsertIndex(int clientX)
    {
        if (_viewModel is null) { return 0; }
        int pinCount = _viewModel.Items.TakeWhile(m => m.IsPinned).Count();
        return StripLayout.ComputeInsertIndex(clientX, _overflow, _viewModel.Items.Count, Metrics, draggingPinned: false, pinCount);
    }

    public void Resize(int widthPx, int heightPx, uint dpi)
    {
        int nextW = Math.Max(1, widthPx);
        int nextH = Math.Max(1, heightPx);
        uint nextDpi = dpi == 0 ? DpiScale.BaselineDpi : dpi;
        if (nextW == _widthPx && nextH == _heightPx && nextDpi == _dpi) { return; }

        _widthPx = nextW;
        _heightPx = nextH;
        _dpi = nextDpi;

        _root.Size = _backdropVisual.Size = _tintVisual.Size = _contentVisual.Size = new Vector2(_widthPx, _heightPx);

        CompositionInterop.ResizeSurface(_surface, _widthPx, _heightPx);
        UpdateOuterShape();
        RecomputeOverflow();
        UpdatePills(animate: false);
        Redraw();
    }

    public void UpdateModel(TabStripViewModel model)
    {
        _viewModel = model;
        _pills.ApplyTheme(_theme, GetActiveAccentHex());
        RecomputeOverflow();
        UpdatePills(animate: _theme.AreAnimationsEnabled);
        Redraw();
    }

    public void SetHover(int tabIndex, bool isCloseButton, bool isOverflowButton)
    {
        if (_hoveredTab == tabIndex && _hoveredClose == isCloseButton && _hoveredOverflow == isOverflowButton) { return; }
        if (_hoveredTab != tabIndex) { _hoveredTabSinceTickMs = Environment.TickCount64; }
        _hoveredTab = tabIndex;
        _hoveredClose = isCloseButton;
        _hoveredOverflow = isOverflowButton;
        int count = _viewModel?.Items.Count ?? 0;
        bool showPill = tabIndex >= 0 && tabIndex < count && !_viewModel!.Items[tabIndex].IsActive;
        PixelRect hoverRect = showPill ? StripLayout.GetVisibleTabRectPixels(tabIndex, _overflow, Metrics) : default;
        _pills.SetHover(hoverRect, Metrics, showPill, _theme.AreAnimationsEnabled);
        Redraw();
    }

    public void SetDropInsertIndex(int? index) { if (_dropInsertIndex != index) { _dropInsertIndex = index; Redraw(); } }
    public void SetReorderInsertIndex(int? index) { if (_reorderInsertIndex != index) { _reorderInsertIndex = index; Redraw(); } }
    public void ShowNotice(string message, int durationMs = 2000) { _noticeText = message; _noticeExpiresTickMs = Environment.TickCount64 + Math.Max(200, durationMs); Redraw(); }
    public void ClearExpiredNotice() { if (_noticeText is not null && Environment.TickCount64 >= _noticeExpiresTickMs) { _noticeText = null; Redraw(); } }
    public void SetIconBitmap(string iconKey, IconBitmapData? bitmap) { if (_iconCache.SetIcon(iconKey, bitmap)) { Redraw(); } }

    public StripHitResult HitTest(int xPx, int yPx) =>
        StripLayout.HitTest(xPx, yPx, _overflow, Metrics);

    public PixelRect GetTabRectPixels(int index) =>
        StripLayout.GetVisibleTabRectPixels(index, _overflow, Metrics);

    public PixelRect GetCloseRectPixels(int index) =>
        StripLayout.GetCloseRectPixels(GetTabRectPixels(index), Metrics);

    public PixelRect GetOverflowButtonRectPixels() =>
        StripLayout.GetOverflowButtonRectPixels(_overflow, Metrics);

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        if (_target is not null) { _target.Root = null; }
        _root?.Children.RemoveAll();
        if (_backdropVisual is not null) { StripBackdropController.ReplaceBrush(_backdropVisual, null); }
        if (_tintVisual is not null) { StripBackdropController.ReplaceBrush(_tintVisual, null); }
        if (_contentVisual is not null) { _contentVisual.Brush = null; }
        _pills?.Dispose();
        _surfaceBrush?.Dispose();
        _surface?.Dispose();
        _contentVisual?.Dispose();
        _tintVisual?.Dispose();
        _backdropVisual?.Dispose();
        _background?.Dispose();
        _root?.Dispose();
        _outerClip?.Dispose();
        _backgroundClip?.Dispose();
        _target?.Dispose();
        _iconCache.Dispose();
        _painter.Dispose();
    }

    private void UpdateOuterShape()
    {
        StripMetrics m = Metrics;
        SetShape(_outerClip, m, inset: 0, bottomInset: 0);
        SetShape(_backgroundClip, m, inset: 1, bottomInset: m.HasGap ? 1 : 0);
    }

    private static void SetShape(RectangleClip clip, StripMetrics m, int inset, int bottomInset)
    {
        float top = Math.Max(0, m.StripRadius - inset), bottom = Math.Max(0, m.StripBottomRadius - inset);
        (clip.Left, clip.Top, clip.Right, clip.Bottom) = (inset, inset, m.WidthPx - inset, m.HeightPx - bottomInset);
        clip.TopLeftRadius = clip.TopRightRadius = new Vector2(top, top);
        clip.BottomLeftRadius = clip.BottomRightRadius = new Vector2(bottom, bottom);
    }

    private void RecomputeOverflow()
    {
        _overflow = _viewModel is null
            ? default
            : StripLayout.ComputeOverflow(_viewModel.Items, _scrollOffset, Metrics);
        _scrollOffset = _overflow.VisibleStart;
    }

    private string? GetActiveAccentHex()
    {
        int idx = FindActiveIndex();
        return idx >= 0 && _viewModel is not null ? _viewModel.Items[idx].AccentColorHex : null;
    }

    private void UpdatePills(bool animate)
    {
        int activeIndex = FindActiveIndex();
        PixelRect activeRect = activeIndex >= 0 ? GetTabRectPixels(activeIndex) : default;
        _pills.SetActive(activeRect, Metrics, animate && !activeRect.IsEmpty);
    }

    private int FindActiveIndex()
    {
        if (_viewModel is null) { return -1; }
        for (int i = 0; i < _viewModel.Items.Count; i++)
        {
            if (_viewModel.Items[i].IsActive) { return i; }
        }
        return -1;
    }

    private void Redraw()
    {
        if (_disposed || _widthPx <= 0 || _heightPx <= 0) { return; }
        nint rawCtx = CompositionInterop.BeginSurfaceDraw(_surface, typeof(ID2D1DeviceContext).GUID, out System.Drawing.Point offset);
        if (rawCtx == 0) { CompositionInterop.EndSurfaceDraw(_surface); return; }

        ID2D1DeviceContext* ctx = (ID2D1DeviceContext*)rawCtx;
        try
        {
            // BeginDraw on CompositionDrawingSurface returns an already-active device context.
            // Translate by the returned surface offset and do not call ctx->BeginDraw or ctx->EndDraw.
            ctx->SetDpi(DpiScale.BaselineDpi, DpiScale.BaselineDpi);
            D2D_MATRIX_3X2_F transform = new() { Anonymous = { _11 = 1f, _22 = 1f, _31 = offset.X, _32 = offset.Y } };
            ctx->SetTransform(&transform);
            D2D1_COLOR_F clear = new() { r = 0, g = 0, b = 0, a = 0 };
            ctx->Clear(&clear);
            if (_viewModel is not null && _viewModel.Items.Count > 0)
            {
                string? activeNotice = _noticeText is not null && Environment.TickCount64 < _noticeExpiresTickMs ? _noticeText : null;
                if (activeNotice is null) { _noticeText = null; }
                _painter.DrawStrip(ctx, _viewModel, _theme, _iconCache, new StripPaintState(
                    Metrics, _overflow, _hoveredTab, _hoveredClose, _hoveredOverflow, _reorderInsertIndex ?? _dropInsertIndex, activeNotice));
            }
        }
        finally
        {
            ctx->Release();
            CompositionInterop.EndSurfaceDraw(_surface);
        }
    }
}
