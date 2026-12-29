namespace WindowsTabber.Core;

/// <summary>
/// Side-effect commands returned by the Core reducer for Platform and Strip to execute.
/// </summary>
public abstract record EffectCommand;

public sealed record CreateStripCommand(
    Guid GroupId,
    WindowIdentity AnchorWindow,
    PixelRect Bounds,
    uint Dpi,
    IReadOnlyList<TabMember> Tabs,
    WindowIdentity ActiveWindow) : EffectCommand;

public sealed record MoveStripCommand(
    Guid GroupId,
    WindowIdentity AnchorWindow,
    PixelRect Bounds,
    uint Dpi) : EffectCommand;

public sealed record UpdateStripTabsCommand(
    Guid GroupId,
    IReadOnlyList<TabMember> Tabs,
    WindowIdentity ActiveWindow) : EffectCommand;

public sealed record ShowStripCommand(Guid GroupId, WindowIdentity AnchorWindow) : EffectCommand;

public sealed record RaiseStripCommand(Guid GroupId, WindowIdentity AnchorWindow) : EffectCommand;

public sealed record HideStripCommand(Guid GroupId) : EffectCommand;

public sealed record DestroyStripCommand(Guid GroupId) : EffectCommand;

public sealed record MoveWindowCommand(WindowIdentity Target, PixelRect Bounds) : EffectCommand;

public sealed record StackBehindCommand(
    WindowIdentity Inactive,
    WindowIdentity Active,
    PixelRect Bounds) : EffectCommand;

public sealed record MinimizeWindowCommand(WindowIdentity Target) : EffectCommand;

public sealed record RestoreWindowCommand(WindowIdentity Target) : EffectCommand;

public sealed record RestoreInactiveCommand(WindowIdentity Target, PixelRect Bounds) : EffectCommand;

public sealed record RestoreForGroupMaximizeCommand(
    WindowIdentity Target,
    PixelRect MaximizedBounds,
    PixelRect NormalBounds) : EffectCommand;

public sealed record ModalBlockedFeedbackCommand(Guid GroupId, WindowIdentity ActiveWindow) : EffectCommand;

public sealed record ActivateWindowCommand(WindowIdentity Target) : EffectCommand;

public sealed record WriteJournalCommand(IReadOnlyList<TabGroup> Groups) : EffectCommand;
