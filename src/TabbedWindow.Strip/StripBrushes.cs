using Windows.Win32.Graphics.Direct2D;
using Windows.Win32.Graphics.Direct2D.Common;

namespace TabbedWindow.Strip;

/// <summary>The Direct2D brushes (paint colors) for one drawing of the strip. The caller must release them.</summary>
internal unsafe struct StripBrushes
{
    public ID2D1SolidColorBrush* Text, Muted, Warn, CloseHover, Accent, Divider, Outline, FloatingTab;

    public readonly bool IsComplete => Text is not null && Muted is not null && Warn is not null
        && CloseHover is not null && Accent is not null && Divider is not null && Outline is not null && FloatingTab is not null;

    public static StripBrushes Create(ID2D1DeviceContext* ctx, StripTheme theme) => new()
    {
        Text = CreateOne(ctx, theme.ActiveText),
        Muted = CreateOne(ctx, theme.MutedText),
        Warn = CreateOne(ctx, StripTheme.WarningDot),
        CloseHover = CreateOne(ctx, theme.CloseHoverFill),
        Accent = CreateOne(ctx, theme.AccentColorF),
        Divider = CreateOne(ctx, theme.DividerColorF),
        Outline = CreateOne(ctx, theme.OutlineColorF),
        FloatingTab = CreateOne(ctx, theme.FloatingTabColorF)
    };

    public readonly void Release()
    {
        ReleaseOne(Text);
        ReleaseOne(Muted);
        ReleaseOne(Warn);
        ReleaseOne(CloseHover);
        ReleaseOne(Accent);
        ReleaseOne(Divider);
        ReleaseOne(Outline);
        ReleaseOne(FloatingTab);
    }

    private static ID2D1SolidColorBrush* CreateOne(ID2D1DeviceContext* ctx, D2D1_COLOR_F color)
    {
        ID2D1SolidColorBrush* brush = null;
        ctx->CreateSolidColorBrush(&color, null, &brush);
        return brush;
    }

    private static void ReleaseOne(ID2D1SolidColorBrush* brush)
    {
        if (brush is not null) { _ = brush->Release(); }
    }
}
