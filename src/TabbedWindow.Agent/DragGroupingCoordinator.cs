using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;

namespace TabbedWindow.Agent;

/// <summary>
/// Follows one window drag from start to end: shows where the window would land, and groups it on release.
/// Escape cancels the drag, and a tab that was just torn off does not jump back for 500 ms. Polls only during active drags.
/// </summary>
internal sealed class DragGroupingCoordinator(
    uint ownPid,
    DropPreviewWindow preview,
    DropTargetFinder finder,
    DragInput input,
    Func<IReadOnlyList<string>> getExcluded,
    Func<GroupingModifier> getModifier,
    Func<bool> isPaused,
    Func<nint, nint, int?, bool> attachIncoming)
{
    private const long HoverDwellMs = 80;
    // Without the modifier key, the user can also just be passing over the button.
    private const long AddButtonDwellMs = 250;
    private const long TearOffCooldownMs = 500;

    private sealed record DragSession(WindowIdentity Source, PixelRect StartBounds, uint StartDpi, bool IsMouseDrag)
    {
        public bool CancelledByEscape { get; init; }
        /// <summary>Why the dragged window can never join a group. The preview then says so.</summary>
        public WindowExclusionReason Refusal { get; init; }
        public (nint Hwnd, bool IsAddButton) HoverKey { get; init; }
        public long HoverStartTickMs { get; init; }
    }

    private readonly Dictionary<(WindowIdentity Window, Guid GroupId), long> _cooldowns = [];
    private DragSession? _active;

    public bool HasActiveDrag => _active is not null;

    public void RecordTearOffCooldown(WindowIdentity window, Guid groupId) =>
        _cooldowns[(window, groupId)] = Environment.TickCount64 + TearOffCooldownMs;

    public void BeginDrag(nint hwnd, WindowIdentity id)
    {
        preview.Hide();
        _active = null;
        if (isPaused() || WindowInspector.TryGetExtendedFrameBounds(hwnd) is not { } bounds) { return; }
        // Tool windows, pop-ups and similar are never meant to be grouped, so they need no explanation.
        WindowExclusionReason reason = WindowEligibilityInspector.EvaluateEligibility(hwnd, ownPid, getExcluded()).Reason;
        if (reason is not (WindowExclusionReason.None or WindowExclusionReason.Elevated or WindowExclusionReason.ExcludedProcess)) { return; }
        _active = new DragSession(id, bounds, WindowInspector.GetWindowDpi(hwnd), input.IsMouseButtonDown()) { Refusal = reason };
    }

    public void Cancel(nint hwnd)
    {
        if (_active?.Source.Hwnd != hwnd) { return; }
        _active = null;
        preview.Hide();
    }

    public void HidePreview() => preview.Hide();

    public void Poll()
    {
        if (_active is not { } session) { return; }
        if (WindowInspector.TryGetIdentity(session.Source.Hwnd) != session.Source || isPaused())
        {
            _active = null;
            preview.Hide();
            return;
        }

        if (input.IsEscapeDown()) { _active = session = session with { CancelledByEscape = true }; }
        if (FindTarget(session) is not { } target)
        {
            _active = session with { HoverKey = default };
            preview.Hide();
            return;
        }

        (nint, bool) key = (target.Found.Hwnd, target.IsAddButton);
        if (session.HoverKey != key) { _active = session = session with { HoverKey = key, HoverStartTickMs = Environment.TickCount64 }; }
        if (HasDwelled(session, target)) { preview.Show(finder.Describe(target, session.Source.Hwnd, session.Refusal), finder.GetTopWindow(session.Source)); }
        else { preview.Hide(); }
    }

    /// <summary>Groups the window when it was released on a target. Returns false when this was an ordinary move.</summary>
    public bool TryCompleteDrop(nint hwnd, WindowIdentity id)
    {
        DragSession? session = _active;
        _active = null;
        preview.Hide();
        if (session is null || session.Source != id || isPaused() || WindowInspector.TryGetIdentity(hwnd) != id) { return false; }
        if (FindTarget(session) is not { Found.IsRefused: false } target) { return false; }
        // The user must have seen the cue first, because no key shows the intention.
        if (!input.IsModifierDown(getModifier()) && !(session.HoverKey == (target.Found.Hwnd, true) && HasDwelled(session, target))) { return false; }
        if (!WindowEligibilityInspector.EvaluateEligibility(hwnd, ownPid, getExcluded()).IsEligible) { return false; }
        return attachIncoming(target.Anchor, hwnd, target.InsertIndex);
    }

    private DropTarget? FindTarget(DragSession session)
    {
        if (session.CancelledByEscape || input.IsEscapeDown() || !session.IsMouseDrag || input.GetCursor() is not { } cursor || IsResizeGesture(session)) { return null; }
        DropTarget? target = finder.Find(session.Source, cursor.X, cursor.Y, input.IsModifierDown(getModifier()));
        return target?.Group is { } group && IsInCooldown(session.Source, group.Id) ? null : target;
    }

    private bool HasDwelled(DragSession session, DropTarget target)
    {
        long needed = target.IsAddButton && !input.IsModifierDown(getModifier()) ? AddButtonDwellMs : HoverDwellMs;
        return Environment.TickCount64 - session.HoverStartTickMs >= needed;
    }

    // Compares sizes without the display scaling, so that moving to another monitor does not look like a resize.
    private static bool IsResizeGesture(DragSession session)
    {
        if (WindowInspector.TryGetExtendedFrameBounds(session.Source.Hwnd) is not { } now) { return false; }
        double scaleNow = GetScale(WindowInspector.GetWindowDpi(session.Source.Hwnd)), scaleBefore = GetScale(session.StartDpi);
        return Math.Abs((now.Width / scaleNow) - (session.StartBounds.Width / scaleBefore)) > 4.0
            || Math.Abs((now.Height / scaleNow) - (session.StartBounds.Height / scaleBefore)) > 4.0;
    }

    private static double GetScale(uint dpi) => dpi == 0 ? 1.0 : dpi / (double)DpiScale.BaselineDpi;

    private bool IsInCooldown(WindowIdentity source, Guid groupId)
    {
        if (!_cooldowns.TryGetValue((source, groupId), out long expires)) { return false; }
        if (Environment.TickCount64 < expires) { return true; }
        _cooldowns.Remove((source, groupId));
        return false;
    }
}
