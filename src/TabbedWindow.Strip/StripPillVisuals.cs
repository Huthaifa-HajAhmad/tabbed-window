using System.Numerics;
using Windows.UI.Composition;
using TabbedWindow.Core;

namespace TabbedWindow.Strip;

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
    private readonly ShapeVisual _underlineVisual;
    private readonly CompositionRoundedRectangleGeometry _underlineGeo;
    private readonly CompositionSpriteShape _underlineShape;
    private CompositionColorBrush? _hoverFill;
    private CompositionColorBrush? _activeFill;
    private CompositionColorBrush? _activeStroke;
    private CompositionColorBrush? _underlineFill;
    private TabStripStyle _style = TabStripStyle.Pill;
    private AccentMark _accentMark;
    private bool _disposed;

    public ShapeVisual HoverVisual => _hoverVisual;
    public ShapeVisual ActiveVisual => _activeVisual;
    public ShapeVisual UnderlineVisual => _underlineVisual;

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

        _underlineGeo = compositor.CreateRoundedRectangleGeometry();
        _underlineShape = compositor.CreateSpriteShape(_underlineGeo);
        _underlineVisual = compositor.CreateShapeVisual();
        _underlineVisual.IsVisible = false;
        _underlineVisual.Shapes.Add(_underlineShape);
    }

    public void ApplyTheme(StripTheme theme, string? activeAccentHex = null)
    {
        _style = theme.TabStyle;
        _accentMark = theme.AccentMark;
        Windows.UI.Color fill = _style == TabStripStyle.Underlined ? theme.UnderlinedActiveFill : theme.ActivePillFill;
        ReplaceColorBrush(ref _hoverFill, theme.HoverPillFill, brush => _hoverShape.FillBrush = brush);
        ReplaceColorBrush(ref _activeFill, fill, brush => _activeShape.FillBrush = brush);
        ReplaceColorBrush(ref _activeStroke, theme.ActivePillStroke, brush => _activeShape.StrokeBrush = brush);
        ReplaceColorBrush(ref _underlineFill, theme.ParseAccentOrDefault(activeAccentHex), brush => _underlineShape.FillBrush = brush);
    }

    public void SetActive(PixelRect rect, StripMetrics m, bool animate)
    {
        if (rect.IsEmpty)
        {
            _activeVisual.IsVisible = false;
            _underlineVisual.IsVisible = false;
            return;
        }

        _activeVisual.IsVisible = true;
        float scale = m.Scale;
        float w = Math.Max(2f, rect.Width);
        float h = Math.Max(2f, rect.Height);

        _activeVisual.Size = new Vector2(w, h);
        ShapeTab(_activeGeo, w, h, m);

        bool showUnderline = _accentMark != AccentMark.None;
        _underlineVisual.IsVisible = showUnderline;
        float barH = Math.Max(2f, 2.5f * scale);
        // A short line is also narrow enough for a pinned tab. A line on top stays clear of the round corners.
        float barW = _accentMark switch
        {
            AccentMark.ShortBottomLine => 20f * scale,
            AccentMark.TopLine => Math.Max(10f * scale, w - (2f * Math.Max(6f * scale, m.TabRadius))),
            _ => Math.Max(10f * scale, w - (12f * scale))
        };
        Vector3 barDest = new(rect.Left + ((w - barW) * 0.5f), _accentMark == AccentMark.TopLine ? rect.Top : rect.Bottom - barH, 0f);
        _underlineVisual.Size = new Vector2(barW, barH);
        _underlineGeo.Size = new Vector2(barW, barH);
        _underlineGeo.CornerRadius = new Vector2(barH * 0.5f, barH * 0.5f);

        Vector3 destination = new(rect.Left, rect.Top, 0f);
        MoveVisual(_activeVisual, destination, animate);
        MoveVisual(_underlineVisual, barDest, animate && showUnderline);
    }

    private static void ShapeTab(CompositionRoundedRectangleGeometry geometry, float width, float height, StripMetrics m)
    {
        float radius = Math.Min(m.TabRadius, height * 0.5f);
        // The visual cuts off everything outside its own size. A shape that is taller than the
        // visual therefore keeps its round top corners and loses its round bottom corners.
        float hiddenHeight = m.Style == TabStripStyle.Connected ? radius + 1f : 0f;
        geometry.Offset = new Vector2(0.5f, 0.5f);
        geometry.Size = new Vector2(Math.Max(1f, width - 1f), Math.Max(1f, height - 1f + hiddenHeight));
        geometry.CornerRadius = new Vector2(radius, radius);
    }

    private void MoveVisual(Visual visual, Vector3 destination, bool animate)
    {
        if (!animate)
        {
            visual.StopAnimation(nameof(Visual.Offset));
            visual.Offset = destination;
            return;
        }

        using SpringVector3NaturalMotionAnimation spring = _compositor.CreateSpringVector3Animation();
        spring.FinalValue = destination;
        spring.DampingRatio = 0.9f;
        spring.Period = TimeSpan.FromMilliseconds(50);
        visual.StartAnimation(nameof(Visual.Offset), spring);
    }

    public void SetHover(PixelRect rect, StripMetrics m, bool visible, bool animate)
    {
        if (!visible || rect.IsEmpty)
        {
            FadeHover(0f, animate ? 150 : 0);
            return;
        }

        float w = Math.Max(1f, rect.Width);
        float h = Math.Max(1f, rect.Height);

        _hoverVisual.Offset = new Vector3(rect.Left, rect.Top, 0f);
        _hoverVisual.Size = new Vector2(w, h);
        ShapeTab(_hoverGeo, w, h, m);
        FadeHover(1f, animate ? 100 : 0);
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        _hoverVisual.StopAnimation(nameof(Visual.Opacity));
        _activeVisual.StopAnimation(nameof(Visual.Offset));
        _underlineVisual.StopAnimation(nameof(Visual.Offset));
        _hoverShape.FillBrush = null;
        _activeShape.FillBrush = null;
        _activeShape.StrokeBrush = null;
        _underlineShape.FillBrush = null;
        _hoverFill?.Dispose();
        _activeFill?.Dispose();
        _activeStroke?.Dispose();
        _underlineFill?.Dispose();
        _hoverVisual.Shapes.Clear();
        _activeVisual.Shapes.Clear();
        _underlineVisual.Shapes.Clear();
        _hoverShape.Dispose();
        _activeShape.Dispose();
        _underlineShape.Dispose();
        _hoverGeo.Dispose();
        _activeGeo.Dispose();
        _underlineGeo.Dispose();
        _hoverVisual.Dispose();
        _activeVisual.Dispose();
        _underlineVisual.Dispose();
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
