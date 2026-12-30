using TabbedWindow.Core;

namespace TabbedWindow.Strip;

/// <summary>
/// Size, scaling and style of one strip. Layout, painting and hit testing all share it,
/// so a tab is always clickable exactly where it is drawn.
/// </summary>
internal readonly record struct StripMetrics(int WidthPx, int HeightPx, uint Dpi, TabStripStyle Style, TabLook Look, bool HasGap)
{
    public float Scale => (Dpi == 0 ? DpiScale.BaselineDpi : Dpi) / (float)DpiScale.BaselineDpi;
    public float Pad => StripOverflowLayout.OuterPaddingDip * Scale;
    public int PadPx => (int)Math.Round(Pad);
    public float Gap => StripOverflowLayout.TabGapDip * Scale;

    /// <summary>A very narrow strip needs all its room for the tabs.</summary>
    public bool ShowsAddButton => Look.ShowAddButton && WidthPx >= StripOverflowLayout.AddButtonMinStripWidthDip * Scale;

    /// <summary>The part of the width that tabs and the overflow button share. The add button gets the rest.</summary>
    public int TabAreaPx => ShowsAddButton ? WidthPx - (int)Math.Ceiling((StripOverflowLayout.AddButtonWidthDip * Scale) + Gap) : WidthPx;

    /// <summary>Connected tabs reach the bottom edge, so they meet the window below.</summary>
    public int TabBottomPx => Style == TabStripStyle.Connected ? HeightPx : HeightPx - PadPx;

    public float TabRadius => Look.CornerRadiusDips * Scale;
    public float StripRadius => Look.CornerRadiusDips == 0 ? 0f : (Look.CornerRadiusDips + 2) * Scale;

    /// <summary>The bottom stays square while the strip touches its window.</summary>
    public float StripBottomRadius => HasGap ? StripRadius : 0f;

    public float IconSize => (Style == TabStripStyle.Compact ? 14f : 16f) * Scale;
}
