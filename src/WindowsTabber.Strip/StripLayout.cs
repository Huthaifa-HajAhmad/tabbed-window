using WindowsTabber.Core;

namespace WindowsTabber.Strip;

internal readonly record struct StripHitResult(int TabIndex, bool IsCloseButton, bool IsEmptySpace);

/// <summary>
/// Pure DIP-to-pixel layout and hit-testing math for the 36-DIP tab strip.
/// </summary>
internal static class StripLayout
{
    public const float OuterPaddingDip = 4f;
    public const float TabMinWidthDip = 76f;
    public const float TabMaxWidthDip = 228f;
    public const float TabGapDip = 2f;
    public const float CloseButtonSizeDip = 24f;
    public const float CloseButtonInsetDip = 4f;
    public const float PillCornerRadiusDip = 4f;

    public static PixelRect GetTabRectPixels(int index, int tabCount, int widthPx, int heightPx, uint dpi)
    {
        if (tabCount <= 0 || index < 0 || index >= tabCount)
        {
            return new PixelRect(0, 0, 0, 0);
        }

        float scale = dpi / (float)DpiScale.BaselineDpi;
        float pad = OuterPaddingDip * scale;
        float gap = TabGapDip * scale;
        float available = Math.Max(1f, widthPx - (pad * 2f) - (gap * Math.Max(0, tabCount - 1)));
        float tabWidth = Math.Clamp(available / tabCount, TabMinWidthDip * scale, TabMaxWidthDip * scale);

        int left = (int)Math.Round(pad + (index * (tabWidth + gap)));
        int right = (int)Math.Round(left + tabWidth);
        return new PixelRect(left, (int)Math.Round(pad), Math.Min(widthPx - (int)Math.Round(pad), right), heightPx - (int)Math.Round(pad));
    }

    public static PixelRect GetCloseRectPixels(PixelRect tab, uint dpi)
    {
        if (tab.IsEmpty)
        {
            return tab;
        }

        float scale = dpi / (float)DpiScale.BaselineDpi;
        int size = (int)Math.Round(CloseButtonSizeDip * scale);
        int inset = (int)Math.Round(CloseButtonInsetDip * scale);
        int left = Math.Max(tab.Left, tab.Right - size - inset);
        int top = tab.Top + ((tab.Height - size) / 2);
        return new PixelRect(left, top, left + size, top + size);
    }

    public static StripHitResult HitTest(int xPx, int yPx, int tabCount, int widthPx, int heightPx, uint dpi)
    {
        if (yPx < 0 || yPx >= heightPx || xPx < 0 || xPx >= widthPx)
        {
            return new StripHitResult(-1, false, false);
        }

        for (int i = 0; i < tabCount; i++)
        {
            PixelRect tab = GetTabRectPixels(i, tabCount, widthPx, heightPx, dpi);
            if (!tab.Contains(xPx, yPx))
            {
                continue;
            }

            PixelRect close = GetCloseRectPixels(tab, dpi);
            return new StripHitResult(i, close.Contains(xPx, yPx), false);
        }

        return new StripHitResult(-1, false, true);
    }
}
