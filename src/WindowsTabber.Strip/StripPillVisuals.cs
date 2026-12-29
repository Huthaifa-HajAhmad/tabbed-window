using System.Numerics;
using Windows.UI.Composition;
using WindowsTabber.Core;

namespace WindowsTabber.Strip;

/// <summary>
/// Manages the rounded Composition ShapeVisual pills for the active tab (with spring motion)
/// and hovered tab (with opacity fade). Disposes every WinRT object deterministically.
/// </summary>
internal sealed class StripPillVisuals : IDisposable
{
    private readonly Compositor _compositor;
    private readonly ShapeVisual _hoverVisual;
    private readonly CompositionRoundedRectangleGeometry _hoverGeo;
    private readonly CompositionSpriteShape _hoverShape;
    private readonly ShapeVisual _activeVisual;
    private readonly CompositionRoundedRectangleGeometry _activeGeo;
    private readonly CompositionSpriteShape _activeShape;
    private CompositionColorBrush? _hoverFill;
    private CompositionColorBrush? _activeFill;
    private CompositionColorBrush? _activeStroke;
    private bool _disposed;

    public ShapeVisual HoverVisual => _hoverVisual;
    public ShapeVisual ActiveVisual => _activeVisual;

    public StripPillVisuals(Compositor compositor)
    {
        _compositor = compositor;

        _hoverGeo = compositor.CreateRoundedRectangleGeometry();
        _hoverShape = compositor.CreateSpriteShape(_hoverGeo);
        _hoverVisual = compositor.CreateShapeVisual();
        _hoverVisual.Opacity = 0f;
        _hoverVisual.Shapes.Add(_hoverShape);

        _activeGeo = compositor.CreateRoundedRectangleGeometry();
        _activeShape = compositor.CreateSpriteShape(_activeGeo);
        _activeShape.StrokeThickness = 1f;
        _activeVisual = compositor.CreateShapeVisual();
        _activeVisual.IsVisible = false;
        _activeVisual.Shapes.Add(_activeShape);
    }

    public void ApplyTheme(StripTheme theme)
    {
        ReplaceColorBrush(ref _hoverFill, theme.HoverPillFill, brush => _hoverShape.FillBrush = brush);
        ReplaceColorBrush(ref _activeFill, theme.ActivePillFill, brush => _activeShape.FillBrush = brush);
        ReplaceColorBrush(ref _activeStroke, theme.ActivePillStroke, brush => _activeShape.StrokeBrush = brush);
    }

    public void SetActive(PixelRect rect, uint dpi, bool animate)
    {
        if (rect.IsEmpty)
        {
            _activeVisual.IsVisible = false;
            return;
        }

        _activeVisual.IsVisible = true;
        float scale = dpi / (float)DpiScale.BaselineDpi;
        float radius = StripLayout.PillCornerRadiusDip * scale;
        float w = Math.Max(2f, rect.Width);
        float h = Math.Max(2f, rect.Height);

        _activeVisual.Size = new Vector2(w, h);
        _activeGeo.Offset = new Vector2(0.5f, 0.5f);
        _activeGeo.Size = new Vector2(Math.Max(1f, w - 1f), Math.Max(1f, h - 1f));
        _activeGeo.CornerRadius = new Vector2(radius, radius);

        Vector3 destination = new(rect.Left, rect.Top, 0f);
        if (!animate)
        {
            _activeVisual.StopAnimation(nameof(Visual.Offset));
            _activeVisual.Offset = destination;
            return;
        }

        using SpringVector3NaturalMotionAnimation spring = _compositor.CreateSpringVector3Animation();
        spring.FinalValue = destination;
        spring.DampingRatio = 0.9f;
        spring.Period = TimeSpan.FromMilliseconds(50);
        _activeVisual.StartAnimation(nameof(Visual.Offset), spring);
    }

    public void SetHover(PixelRect rect, uint dpi, bool visible, bool animate)
    {
        if (!visible || rect.IsEmpty)
        {
            FadeHover(0f, animate ? 150 : 0);
            return;
        }

        float scale = dpi / (float)DpiScale.BaselineDpi;
        float radius = StripLayout.PillCornerRadiusDip * scale;
        float w = Math.Max(1f, rect.Width);
        float h = Math.Max(1f, rect.Height);

        _hoverVisual.Offset = new Vector3(rect.Left, rect.Top, 0f);
        _hoverVisual.Size = new Vector2(w, h);
        _hoverGeo.Size = new Vector2(w, h);
        _hoverGeo.CornerRadius = new Vector2(radius, radius);
        FadeHover(1f, animate ? 100 : 0);
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _hoverVisual.StopAnimation(nameof(Visual.Opacity));
        _activeVisual.StopAnimation(nameof(Visual.Offset));
        _hoverShape.FillBrush = null;
        _activeShape.FillBrush = null;
        _activeShape.StrokeBrush = null;
        _hoverFill?.Dispose();
        _activeFill?.Dispose();
        _activeStroke?.Dispose();
        _hoverVisual.Shapes.Clear();
        _activeVisual.Shapes.Clear();
        _hoverShape.Dispose();
        _activeShape.Dispose();
        _hoverGeo.Dispose();
        _activeGeo.Dispose();
        _hoverVisual.Dispose();
        _activeVisual.Dispose();
    }

    private void FadeHover(float targetOpacity, int durationMs)
    {
        if (durationMs <= 0)
        {
            _hoverVisual.StopAnimation(nameof(Visual.Opacity));
            _hoverVisual.Opacity = targetOpacity;
            return;
        }

        using ScalarKeyFrameAnimation anim = _compositor.CreateScalarKeyFrameAnimation();
        anim.InsertKeyFrame(1f, targetOpacity);
        anim.Duration = TimeSpan.FromMilliseconds(durationMs);
        _hoverVisual.StartAnimation(nameof(Visual.Opacity), anim);
    }

    private void ReplaceColorBrush(ref CompositionColorBrush? field, Windows.UI.Color color, Action<CompositionBrush> assign)
    {
        CompositionColorBrush? previous = field;
        field = _compositor.CreateColorBrush(color);
        assign(field);
        previous?.Dispose();
    }
}
