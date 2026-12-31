namespace TabbedWindow.Core;

/// <summary>
/// Input events fed into the pure Core state reducer from Win32 hooks or strip interactions.
/// </summary>
public abstract record WindowEvent;

public sealed record GroupWindowsRequested(
    TabMember Target,
    TabMember Incoming,
    bool ActivateIncoming = false,
    int? InsertIndex = null) : WindowEvent;

/// <summary>The user dragged a tab from its strip to the strip of another group.</summary>
/// <param name="InsertIndex">Position of the tab. Null means after the last tab.</param>
public sealed record MoveTabToGroupRequested(WindowIdentity Window, Guid TargetGroupId, int? InsertIndex) : WindowEvent;

public sealed record SwitchTabRequested(Guid GroupId, WindowIdentity Target) : WindowEvent;

public sealed record WindowActivated(WindowIdentity Window) : WindowEvent;

public sealed record TabActivationFailed(Guid GroupId, WindowIdentity Target) : WindowEvent;

public sealed record DragStarted(WindowIdentity Window) : WindowEvent;

public sealed record DragEnded(
    WindowIdentity Window,
    PixelRect Bounds,
    uint Dpi,
    PixelRect WorkArea) : WindowEvent;

public sealed record WindowBoundsChanged(
    WindowIdentity Window,
    PixelRect Bounds,
    uint Dpi,
    PixelRect WorkArea) : WindowEvent;

public sealed record DetachTabRequested(Guid GroupId, WindowIdentity Window) : WindowEvent;

public sealed record WindowDestroyed(WindowIdentity Window) : WindowEvent;

public sealed record ToggleGroupMaximizeRequested(
    Guid GroupId,
    PixelRect WorkArea,
    uint Dpi) : WindowEvent;

public sealed record FullscreenChanged(WindowIdentity Window, bool IsFullscreen) : WindowEvent;

public sealed record TitleChanged(WindowIdentity Window, string Title) : WindowEvent;

public sealed record InactiveModeChanged(InactiveWindowMode NewMode) : WindowEvent;

public sealed record ReorderTabRequested(Guid GroupId, WindowIdentity Window, int NewIndex) : WindowEvent;

public sealed record GroupMinimized(WindowIdentity ActiveWindow) : WindowEvent;

public sealed record GroupRestored(
    WindowIdentity Window,
    PixelRect Bounds,
    uint Dpi,
    PixelRect WorkArea) : WindowEvent;

public sealed record NativeMaximizeObserved(
    WindowIdentity Window,
    PixelRect NormalBounds,
    PixelRect WorkArea,
    uint Dpi) : WindowEvent;

public sealed record UngroupGroupRequested(Guid GroupId) : WindowEvent;

public sealed record UngroupAllRequested : WindowEvent;

public sealed record WindowResponsivenessChanged(WindowIdentity Window, bool IsUnresponsive) : WindowEvent;

public sealed record ModalStateChanged(WindowIdentity Window, bool IsBlocked) : WindowEvent;

public sealed record VirtualDesktopVisibilityChanged(Guid GroupId, bool IsOnCurrentDesktop) : WindowEvent;

public sealed record StripGapChanged(int StripGapDips) : WindowEvent;

public sealed record StripHeightChanged(int StripHeightDips) : WindowEvent;

public sealed record SetTabPinnedRequested(Guid GroupId, WindowIdentity Window, bool IsPinned) : WindowEvent;

public sealed record SetTabCustomTitleRequested(Guid GroupId, WindowIdentity Window, string? CustomTitle) : WindowEvent;

public sealed record SetTabAccentColorRequested(Guid GroupId, WindowIdentity Window, string? AccentColorHex) : WindowEvent;

public sealed record AutoGroupWindowRequested(
    TabMember Target,
    TabMember Incoming,
    Guid RuleId,
    string RuleName) : WindowEvent;

public sealed record UndoAutoGroupRequested(Guid GroupId, WindowIdentity Window) : WindowEvent;

/// <summary>Brings back a group that the user ended. The windows are the ones that are still open, as they are now.</summary>
public sealed record ReopenGroupRequested(TabGroup Ended, IReadOnlyList<TabMember> OpenWindows) : WindowEvent;

public sealed record RecoverGroupRequested(
    Guid GroupId,
    IReadOnlyList<TabMember> Members,
    WindowIdentity ActiveWindow,
    bool IsGroupMaximized,
    PixelRect? SavedRestoreRect) : WindowEvent;
