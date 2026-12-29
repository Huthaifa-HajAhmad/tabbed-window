using WindowsTabber.Core;

namespace WindowsTabber.Strip;

public sealed record StripVisualOptions(
    BackdropTier BackdropTier,
    TabStripStyle TabStyle,
    int TintOpacityPercent,
    string? AccentColorHex,
    bool HoverPreviewsEnabled)
{
    public static StripVisualOptions Default { get; } = new(
        BackdropTier.SystemTransient, TabStripStyle.Pill, 75, null, true);
}

public enum TabContextAction
{
    TogglePin = 1,
    Rename = 2,
    SetAccentColor = 3,
    ResetCustomStyle = 4,
    UndoAutoGroupAndDisableRule = 5,
    Detach = 6,
    Close = 7
}

public sealed record TabStripItem(
    WindowIdentity Identity,
    string Title,
    bool IsActive,
    bool IsUnresponsive = false,
    string? IconKey = null,
    bool IsPinned = false,
    string? AccentColorHex = null,
    string? AutoGroupedRuleName = null);

public sealed record TabStripViewModel(
    Guid GroupId,
    IReadOnlyList<TabStripItem> Items,
    bool IsGroupMaximized);

/// <summary>
/// View contract for a single group's tab strip so rendering can evolve independently of Core.
/// </summary>
public interface ITabStrip : IDisposable
{
    nint Hwnd { get; }
    BackdropTier ActiveBackdropTier { get; }
    OverflowLayoutResult CurrentOverflow { get; }

    event Action<WindowIdentity>? TabSelected;
    event Action<WindowIdentity>? TabCloseRequested;
    event Action<WindowIdentity>? TabDetachRequested;
    event Action<WindowIdentity, int, int>? TabTearOffRequested;
    event Action<WindowIdentity, int>? TabReorderRequested;
    event Action<WindowIdentity, TabContextAction, string?>? TabContextActionRequested;
    event Action<PixelRect>? OverflowRequested;
    event Action? MaximizeToggleRequested;
    event Action<int, int>? StripDragStarted;
    event Action<int, int>? StripDragMoved;
    event Action? StripDragEnded;

    void UpdateState(TabStripViewModel viewModel);
    void SetBounds(PixelRect bounds, uint dpi);
    void SetZOrderAbove(nint anchorHwnd);
    void SetVisible(bool visible);
    void SetBackdropTier(BackdropTier tier);
    void ApplyVisualOptions(StripVisualOptions options);
    void SetDropInsertIndex(int? index);
    void ShowNotice(string message, int durationMs = 2000);
    void SetIconBitmap(string iconKey, IconBitmapData? bitmap);
    PixelRect GetOverflowButtonScreenRect();
    (WindowIdentity Identity, PixelRect TabScreenRect)? GetHoveredInactiveTabForPreview(long minDwellMs);
    void CancelHoverPreview();
    int ComputeDropInsertIndex(int clientX);
}
