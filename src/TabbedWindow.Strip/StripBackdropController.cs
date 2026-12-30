using System.Runtime.InteropServices;
using Windows.UI.Composition;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.UI.Controls;
using TabbedWindow.Core;

namespace TabbedWindow.Strip;

public sealed record BackdropResult(BackdropTier EffectiveTier, int DwmHResult, bool WallpaperBrushAvailable, string Note);

/// <summary>
/// Implements the three-tier backdrop ladder for a non-activating Windows 11 tab strip:
/// Tier 1 = live glass (CreateHostBackdropBrush + DWMWA_USE_HOSTBACKDROPBRUSH),
/// Tier 2 = blurred wallpaper brush, Tier 3 = solid themed surface.
/// </summary>
public sealed unsafe class StripBackdropController
{
    public BackdropTier ActiveTier { get; private set; } = BackdropTier.SolidThemed;

    public static bool IsTransparencyAvailable()
    {
        StripTheme theme = new();
        return theme.IsTransparencyEnabled && !theme.IsHighContrast;
    }

    internal BackdropResult Apply(
        nint hwnd,
        Compositor compositor,
        SpriteVisual backdropVisual,
        SpriteVisual tintVisual,
        StripTheme theme,
        BackdropTier requested)
    {
        // Windows can only round all four corners. The renderer clips its own shape instead,
        // so the bottom edge can stay square where the strip meets its window.
        int corner = (int)DWM_WINDOW_CORNER_PREFERENCE.DWMWCP_DONOTROUND;
        PInvoke.DwmSetWindowAttribute((HWND)hwnd, DWMWINDOWATTRIBUTE.DWMWA_WINDOW_CORNER_PREFERENCE, &corner, sizeof(int));

        int darkMode = theme.IsLight ? 0 : 1;
        PInvoke.DwmSetWindowAttribute((HWND)hwnd, DWMWINDOWATTRIBUTE.DWMWA_USE_IMMERSIVE_DARK_MODE, &darkMode, sizeof(int));

        uint borderColor = 0xFFFFFFFE; // DWMWA_COLOR_NONE: no system border, because the painter draws the outline.
        PInvoke.DwmSetWindowAttribute((HWND)hwnd, DWMWINDOWATTRIBUTE.DWMWA_BORDER_COLOR, &borderColor, sizeof(uint));

        // Always keep DWM system backdrop off and margins zeroed so our Composition layers stay consistent.
        int none = (int)DWM_SYSTEMBACKDROP_TYPE.DWMSBT_NONE;
        PInvoke.DwmSetWindowAttribute((HWND)hwnd, DWMWINDOWATTRIBUTE.DWMWA_SYSTEMBACKDROP_TYPE, &none, sizeof(int));
        MARGINS zero = default;
        PInvoke.DwmExtendFrameIntoClientArea((HWND)hwnd, &zero);

        if (!theme.HasGlass || requested == BackdropTier.SolidThemed)
        {
            string note = theme.IsHighContrast ? "High contrast active."
                : !theme.IsTransparencyEnabled ? "Windows transparency disabled."
                : "Solid tier or a style without its own background requested.";
            return ApplySolidTier(hwnd, compositor, backdropVisual, tintVisual, theme, 0, note);
        }

        return requested == BackdropTier.SystemTransient
            ? TryApplyLiveGlass(hwnd, compositor, backdropVisual, tintVisual, theme)
            : TryApplyWallpaperBrush(hwnd, compositor, backdropVisual, tintVisual, theme);
    }

    private BackdropResult TryApplyLiveGlass(
        nint hwnd,
        Compositor compositor,
        SpriteVisual backdropVisual,
        SpriteVisual tintVisual,
        StripTheme theme)
    {
        int enable = 1;
        HRESULT hr = PInvoke.DwmSetWindowAttribute((HWND)hwnd, DWMWINDOWATTRIBUTE.DWMWA_USE_HOSTBACKDROPBRUSH, &enable, sizeof(int));
        CompositionBackdropBrush? brush = null;
        if (hr.Succeeded)
        {
            try { brush = compositor.CreateHostBackdropBrush(); }
            catch (COMException ex)
            {
                return ApplySolidTier(hwnd, compositor, backdropVisual, tintVisual, theme, ex.HResult, $"Host backdrop threw COMException (0x{ex.HResult:X8}); fell back to solid.");
            }
        }

        if (brush is not null)
        {
            ActiveTier = BackdropTier.SystemTransient;
            ReplaceBrush(backdropVisual, brush);
            ReplaceBrush(tintVisual, compositor.CreateColorBrush(theme.TintColor(theme.GetTintAlpha(BackdropTier.SystemTransient))));
            return new BackdropResult(ActiveTier, hr.Value, false, "Host backdrop live glass applied.");
        }

        return ApplySolidTier(hwnd, compositor, backdropVisual, tintVisual, theme, hr.Value, $"Host backdrop failed (HRESULT 0x{hr.Value:X8}); fell back to solid.");
    }

    private BackdropResult TryApplyWallpaperBrush(
        nint hwnd,
        Compositor compositor,
        SpriteVisual backdropVisual,
        SpriteVisual tintVisual,
        StripTheme theme)
    {
        int disable = 0;
        PInvoke.DwmSetWindowAttribute((HWND)hwnd, DWMWINDOWATTRIBUTE.DWMWA_USE_HOSTBACKDROPBRUSH, &disable, sizeof(int));

        CompositionBackdropBrush? brush = compositor.TryCreateBlurredWallpaperBackdropBrush();
        if (brush is not null)
        {
            ActiveTier = BackdropTier.BlurredWallpaper;
            ReplaceBrush(backdropVisual, brush);
            ReplaceBrush(tintVisual, compositor.CreateColorBrush(theme.TintColor(theme.GetTintAlpha(BackdropTier.BlurredWallpaper))));
            return new BackdropResult(ActiveTier, 0, true, "Blurred wallpaper brush applied.");
        }

        return ApplySolidTier(hwnd, compositor, backdropVisual, tintVisual, theme, 0, "Blurred wallpaper brush unavailable; fell back to solid.");
    }

    private BackdropResult ApplySolidTier(
        nint hwnd,
        Compositor compositor,
        SpriteVisual backdropVisual,
        SpriteVisual tintVisual,
        StripTheme theme,
        int dwmHResult,
        string note)
    {
        int disable = 0;
        PInvoke.DwmSetWindowAttribute((HWND)hwnd, DWMWINDOWATTRIBUTE.DWMWA_USE_HOSTBACKDROPBRUSH, &disable, sizeof(int));

        ActiveTier = BackdropTier.SolidThemed;
        ReplaceBrush(backdropVisual, null);
        ReplaceBrush(tintVisual, compositor.CreateColorBrush(theme.TintColor(255)));
        return new BackdropResult(ActiveTier, dwmHResult, false, note);
    }

    internal static void ReplaceBrush(SpriteVisual visual, CompositionBrush? next)
    {
        CompositionBrush? previous = visual.Brush;
        visual.Brush = next;
        previous?.Dispose();
    }
}
