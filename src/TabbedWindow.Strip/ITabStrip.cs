using TabbedWindow.Core;

namespace TabbedWindow.Strip;

/// <summary>
/// The part of <see cref="AppSettings"/> that changes how the strip and its popups look.
/// </summary>
public sealed record StripVisualOptions(
    BackdropTier BackdropTier,
    TabStripStyle TabStyle,
    int TintOpacityPercent,
    string? AccentColorHex,
    bool HoverPreviewsEnabled,
    int StripGapDips,
    TabLook Look)
{
    public static StripVisualOptions Default { get; } = From(AppSettings.Default);

    public static StripVisualOptions From(AppSettings settings) => new(
        settings.BackdropTier, settings.TabStyle, settings.TintOpacityPercent, settings.AccentColorHex,
        settings.HoverPreviewsEnabled, settings.StripGapDips, settings.Look ?? new TabLook());
}

public enum TabContextAction
{
    TogglePin = 1,
    Rename = 2,
    SetAccentColor = 3,
    ResetCustomStyle = 4,
    UndoAutoGroupAndDisableRule = 5,
    Detach = 6,
    Close = 7,
    /// <summary>Closes every other tab of the group that is not pinned.</summary>
    CloseOthers = 8
}

/// <summary>What the user can ask for with the buttons and the menu of the strip. It concerns the whole group.</summary>
public enum GroupAction
{
    ShowAllTabs = 1,
    AddWindow = 2,
    ToggleMaximize = 3,
    SaveWorkspace = 4,
    OpenAppearance = 5,
    Ungroup = 6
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
    RgbColor? TitleBarColor { get; }

    event Action<WindowIdentity>? TabSelected;
    event Action<WindowIdentity>? TabCloseRequested;
    event Action<WindowIdentity>? TabDetachRequested;
    event Action<WindowIdentity, int, int>? TabTearOffRequested;
    event Action<WindowIdentity, int>? TabReorderRequested;
    /// <summary>A tab is being dragged outside this strip. The numbers are the mouse position on the screen.</summary>
    event Action<WindowIdentity, int, int>? TabDraggedOutside;
    /// <summary>The dragged tab came back, was released, or the drag was interrupted.</summary>
    event Action? TabDragOutsideEnded;
    /// <summary>Asked when a tab is released outside this strip. True means that the tab found a new place.</summary>
    Func<WindowIdentity, int, int, bool>? TabDropHandler { get; set; }
    event Action<WindowIdentity, TabContextAction, string?>? TabContextActionRequested;
    /// <summary>The rectangle is the place on the screen where a popup for this action belongs.</summary>
    event Action<GroupAction, PixelRect>? GroupActionRequested;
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
    /// <summary>Tells the strip the title bar color of its active window, which the theme Classic continues. Null means not known yet.</summary>
    void SetTitleBarColor(RgbColor? color);
    void ShowNotice(string message, int durationMs = 2000);
    void SetIconBitmap(string iconKey, IconBitmapData? bitmap);
    PixelRect GetOverflowButtonScreenRect();
    PixelRect GetAddButtonScreenRect();
    /// <summary>The place where a window dropped at this index would get its tab.</summary>
    PixelRect GetDropSlotScreenRect(int insertIndex);
    (WindowIdentity Identity, PixelRect TabScreenRect)? GetHoveredInactiveTabForPreview(long minDwellMs);
    void CancelHoverPreview();
    int ComputeDropInsertIndex(int clientX);
}
