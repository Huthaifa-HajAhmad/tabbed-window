using WindowsTabber.Core;

namespace WindowsTabber.Strip;

public sealed record TabStripItem(
    WindowIdentity Identity,
    string Title,
    bool IsActive,
    bool IsUnresponsive = false);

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

    event Action<WindowIdentity>? TabSelected;
    event Action<WindowIdentity>? TabCloseRequested;
    event Action<WindowIdentity>? TabDetachRequested;
    event Action? MaximizeToggleRequested;
    event Action<int, int>? StripDragStarted;
    event Action<int, int>? StripDragMoved;
    event Action? StripDragEnded;

    void UpdateState(TabStripViewModel viewModel);
    void SetBounds(PixelRect bounds, uint dpi);
    void SetZOrderAbove(nint anchorHwnd);
    void SetVisible(bool visible);
    void SetBackdropTier(BackdropTier tier);
}
