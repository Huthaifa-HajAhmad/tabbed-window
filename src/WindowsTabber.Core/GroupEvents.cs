namespace WindowsTabber.Core;

/// <summary>
/// Input events fed into the pure Core state reducer from Win32 hooks or strip interactions.
/// </summary>
public abstract record WindowEvent;

public sealed record GroupWindowsRequested(TabMember Target, TabMember Incoming) : WindowEvent;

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
