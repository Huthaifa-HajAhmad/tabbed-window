using System.Numerics;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;
using WindowsTabber.Core;

namespace WindowsTabber.Strip;

/// <summary>
/// Renders a single group's 36-DIP tab strip onto a Windows.UI.Composition visual tree:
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
    private readonly StripTabPainter _painter;

    private TabStripViewModel? _viewModel;
    private int _widthPx = 1;
    private int _heightPx = 36;
    private uint _dpi = DpiScale.BaselineDpi;
    private int _hoveredTab = -1;
    private bool _hoveredClose;
    private bool _disposed;

    public BackdropTier ActiveBackdropTier => _backdrop.ActiveTier;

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

            _backdropVisual = compositor.CreateSpriteVisual();
            _root.Children.InsertAtTop(_backdropVisual);
            _tintVisual = compositor.CreateSpriteVisual();
            _root.Children.InsertAtTop(_tintVisual);

            _pills = new StripPillVisuals(compositor);
            _root.Children.InsertAtTop(_pills.HoverVisual);
            _root.Children.InsertAtTop(_pills.ActiveVisual);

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

    public BackdropResult ApplyBackdrop(nint hwnd, BackdropTier tier)
    {
        _theme.Refresh();
        BackdropResult result = _backdrop.Apply(hwnd, _host.Compositor, _backdropVisual, _tintVisual, _theme, tier);
        _pills.ApplyTheme(_theme);
        Redraw();
        return result;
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

        Vector2 size = new(_widthPx, _heightPx);
        _root.Size = size;
        _backdropVisual.Size = size;
        _tintVisual.Size = size;
        _contentVisual.Size = size;

        CompositionInterop.ResizeSurface(_surface, _widthPx, _heightPx);
        UpdatePills(animate: false);
        Redraw();
    }

    public void UpdateModel(TabStripViewModel model)
    {
        _viewModel = model;
        UpdatePills(animate: _theme.AreAnimationsEnabled);
        Redraw();
    }

    public void SetHover(int tabIndex, bool isCloseButton)
    {
        if (_hoveredTab == tabIndex && _hoveredClose == isCloseButton) { return; }
        _hoveredTab = tabIndex;
        _hoveredClose = isCloseButton;
        int count = _viewModel?.Items.Count ?? 0;
        bool showPill = tabIndex >= 0 && tabIndex < count && _viewModel!.Items[tabIndex].IsActive == false;
        PixelRect hoverRect = showPill ? StripLayout.GetTabRectPixels(tabIndex, count, _widthPx, _heightPx, _dpi) : default;
        _pills.SetHover(hoverRect, _dpi, showPill, _theme.AreAnimationsEnabled);
        Redraw();
    }

    public StripHitResult HitTest(int xPx, int yPx) =>
        StripLayout.HitTest(xPx, yPx, _viewModel?.Items.Count ?? 0, _widthPx, _heightPx, _dpi);

    public PixelRect GetTabRectPixels(int index) =>
        StripLayout.GetTabRectPixels(index, _viewModel?.Items.Count ?? 0, _widthPx, _heightPx, _dpi);

    public PixelRect GetCloseRectPixels(int index) =>
        StripLayout.GetCloseRectPixels(GetTabRectPixels(index), _dpi);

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
        _root?.Dispose();
        _target?.Dispose();
        _painter.Dispose();
    }

    private void UpdatePills(bool animate)
    {
        int activeIndex = FindActiveIndex();
        PixelRect activeRect = activeIndex >= 0 ? GetTabRectPixels(activeIndex) : default;
        _pills.SetActive(activeRect, _dpi, animate);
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
        if (rawCtx == 0)
        {
            CompositionInterop.EndSurfaceDraw(_surface);
            return;
        }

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
                _painter.DrawTabs(ctx, _viewModel, _theme, _widthPx, _heightPx, _hoveredTab, _hoveredClose, _dpi);
            }
        }
        finally
        {
            ctx->Release();
            CompositionInterop.EndSurfaceDraw(_surface);
        }
    }
}
