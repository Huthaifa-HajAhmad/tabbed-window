namespace TabbedWindow.Core;

/// <summary>
/// Strategy used for inactive tabs in a group. All three keep windows reachable in the taskbar.
/// </summary>
public enum InactiveWindowMode
{
    Stacked = 0,
    StackedMinimizeOnDrag = 1,
    AlwaysMinimized = 2
}

/// <summary>
/// Three-tier backdrop ladder for a non-activating tab strip window.
/// </summary>
public enum BackdropTier
{
    SystemTransient = 1,
    BlurredWallpaper = 2,
    SolidThemed = 3
}

/// <summary>
/// Visual layout mode for a tab group.
/// </summary>
public enum GroupDisplayMode
{
    Normal = 0,
    GroupMaximized = 1,
    FullscreenHidden = 2
}

public sealed record TabMember(
    WindowIdentity Identity,
    string Title,
    PixelRect Bounds,
    uint Dpi,
    PixelRect WorkArea,
    bool IsMinimized = false,
    bool IsUnresponsive = false,
    bool IsPinned = false,
    string? CustomTitle = null,
    string? AccentColorHex = null,
    Guid? AutoGroupedRuleId = null,
    string? AutoGroupedRuleName = null)
{
    public string DisplayTitle => string.IsNullOrWhiteSpace(CustomTitle) ? Title : CustomTitle;
}

public sealed record TabGroup(
    Guid Id,
    IReadOnlyList<TabMember> Members,
    WindowIdentity ActiveWindow,
    GroupDisplayMode DisplayMode,
    PixelRect? SavedRestoreRect = null,
    WindowIdentity? PendingActiveWindow = null,
    bool IsDragging = false,
    bool IsMinimizedHidden = false,
    bool IsDesktopHidden = false,
    bool IsModalBlocked = false)
{
    public bool IsMaximized => DisplayMode == GroupDisplayMode.GroupMaximized;

    public bool ShouldHideStrip =>
        DisplayMode == GroupDisplayMode.FullscreenHidden || IsMinimizedHidden || IsDesktopHidden;

    public TabMember? FindMember(WindowIdentity id)
    {
        for (int i = 0; i < Members.Count; i++)
        {
            if (Members[i].Identity == id)
            {
                return Members[i];
            }
        }

        return null;
    }

    public TabMember ActiveMember => FindMember(ActiveWindow)
        ?? throw new InvalidOperationException("Active window must belong to its group.");
}

public sealed record AppState(
    InactiveWindowMode InactiveMode,
    IReadOnlyList<TabGroup> Groups,
    int StripGapDips = 0,
    int StripHeightDips = StripGeometry.StripHeightDips)
{
    public const int MaxEndedGroups = 5;

    public Guid? LastUsedGroupId { get; init; }

    /// <summary>Groups that the user ended, newest last. "Reopen last group" uses them.</summary>
    public IReadOnlyList<TabGroup> EndedGroups { get; init; } = [];

    public static AppState Create(
        InactiveWindowMode mode = InactiveWindowMode.AlwaysMinimized,
        int stripGapDips = 0,
        int stripHeightDips = StripGeometry.StripHeightDips) =>
        new(
            mode,
            [],
            Math.Clamp(stripGapDips, 0, StripGeometry.MaxStripGapDips),
            Math.Clamp(stripHeightDips, StripGeometry.CompactStripHeightDips, StripGeometry.StripHeightDips));

    public TabGroup? FindGroupById(Guid groupId)
    {
        for (int i = 0; i < Groups.Count; i++)
        {
            if (Groups[i].Id == groupId)
            {
                return Groups[i];
            }
        }

        return null;
    }

    /// <summary>The group with the window that the user worked with last. Falls back to the newest group. Null without groups.</summary>
    public TabGroup? FindLastUsedGroup() =>
        (LastUsedGroupId is { } id ? FindGroupById(id) : null) ?? (Groups.Count > 0 ? Groups[^1] : null);

    public TabGroup? FindGroupByWindow(WindowIdentity id)
    {
        for (int i = 0; i < Groups.Count; i++)
        {
            if (Groups[i].FindMember(id) is not null)
            {
                return Groups[i];
            }
        }

        return null;
    }
}

public sealed record ReduceResult(AppState State, IReadOnlyList<EffectCommand> Commands);
