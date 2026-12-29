using WindowsTabber.Core;
using WindowsTabber.Platform;
using WindowsTabber.Strip;

namespace WindowsTabber.Agent;

/// <summary>
/// Manages live modifier+drag grouping, 80 ms hover dwell preview, latched Escape cancellation,
/// obstruction checks, and 500 ms post-tear-off recapture cooldown. Polls only during active drags.
/// </summary>
internal sealed class DragGroupingCoordinator
{
    private const long HoverDwellMs = 80;
    private const long TearOffCooldownMs = 500;

    private sealed record DragSession(
        WindowIdentity Source,
        PixelRect StartBounds,
        uint StartDpi,
        bool IsMouseDrag,
        bool CancelledByEscape,
        nint HoverKeyHwnd,
        long HoverStartTickMs,
        DropTargetCandidate? Candidate,
        int? InsertIndex);

    private readonly uint _ownPid;
    private readonly DropPreviewWindow _preview;
    private readonly Func<AppState> _getState;
    private readonly Func<Dictionary<Guid, ITabStrip>> _getStrips;
    private readonly Func<IReadOnlyList<string>> _getExcluded;
    private readonly Func<GroupingModifier> _getModifier;
    private readonly Func<bool> _isPaused;
    private readonly Func<nint, bool>? _isOnCurrentDesktop;
    private readonly Action<nint, nint, int?> _attachIncoming;

    private readonly Dictionary<(WindowIdentity Window, Guid GroupId), long> _cooldowns = [];
    private DragSession? _active;
    private Guid? _highlightedStripGroup;

    public DragGroupingCoordinator(
        uint ownPid,
        DropPreviewWindow preview,
        Func<AppState> getState,
        Func<Dictionary<Guid, ITabStrip>> getStrips,
        Func<IReadOnlyList<string>> getExcluded,
        Func<GroupingModifier> getModifier,
        Func<bool> isPaused,
        Func<nint, bool>? isOnCurrentDesktop,
        Action<nint, nint, int?> attachIncoming)
    {
        _ownPid = ownPid;
        _preview = preview;
        _getState = getState;
        _getStrips = getStrips;
        _getExcluded = getExcluded;
        _getModifier = getModifier;
        _isPaused = isPaused;
        _isOnCurrentDesktop = isOnCurrentDesktop;
        _attachIncoming = attachIncoming;
    }

    public bool HasActiveDrag => _active is not null;

    public void RecordTearOffCooldown(WindowIdentity window, Guid groupId) =>
        _cooldowns[(window, groupId)] = Environment.TickCount64 + TearOffCooldownMs;

    public void BeginDrag(nint hwnd, WindowIdentity id)
    {
        ClearPreviewAndHighlight();
        if (_isPaused() || WindowInspector.TryGetExtendedFrameBounds(hwnd) is not { } startBounds) { _active = null; return; }
        bool isMouse = WindowEligibilityInspector.IsPrimaryMouseButtonDown();
        uint startDpi = WindowInspector.GetWindowDpi(hwnd);
        _active = new DragSession(id, startBounds, startDpi, isMouse, CancelledByEscape: false, HoverKeyHwnd: 0, HoverStartTickMs: 0, Candidate: null, InsertIndex: null);
    }

    public void Cancel(nint hwnd)
    {
        if (_active is { } s && s.Source.Hwnd == hwnd)
        {
            _active = null;
            ClearPreviewAndHighlight();
        }
    }

    public void Poll()
    {
        if (_active is not { } session) { return; }
        if (WindowInspector.TryGetIdentity(session.Source.Hwnd) != session.Source || _isPaused())
        {
            _active = null;
            ClearPreviewAndHighlight();
            return;
        }

        if (WindowEligibilityInspector.IsEscapeDown())
        {
            _active = session with { CancelledByEscape = true, Candidate = null, HoverKeyHwnd = 0 };
            ClearPreviewAndHighlight();
            return;
        }

        if (session.CancelledByEscape || !session.IsMouseDrag || !WindowEligibilityInspector.IsModifierDown(_getModifier()))
        {
            _active = session with { Candidate = null, HoverKeyHwnd = 0 };
            ClearPreviewAndHighlight();
            return;
        }

        if (IsResizeGesture(session) || !WindowEligibilityInspector.TryGetCursorPosition(out int x, out int y))
        {
            _active = session with { Candidate = null, HoverKeyHwnd = 0 };
            ClearPreviewAndHighlight();
            return;
        }

        DropTargetCandidate? candidate = ScanCandidate(x, y, session.Source);
        UpdateHoverAndPreview(session, candidate, x);
    }

    public bool TryCompleteDrop(nint hwnd, WindowIdentity id)
    {
        DragSession? session = _active;
        _active = null;
        ClearPreviewAndHighlight();
        if (session is null || !CanCompleteSession(session, hwnd, id)) { return false; }
        if (!WindowEligibilityInspector.TryGetCursorPosition(out int x, out int y)) { return false; }

        DropTargetCandidate? candidate = ScanCandidate(x, y, id);
        if (candidate is not { IsRefused: false } target) { return false; }
        if (!ResolveDropTarget(target, x, hwnd, out nint anchorHwnd, out int? insertIndex)) { return false; }
        _attachIncoming(anchorHwnd, hwnd, insertIndex);
        return true;
    }

    private bool ResolveDropTarget(DropTargetCandidate target, int cursorX, nint draggedHwnd, out nint anchorHwnd, out int? insertIndex)
    {
        anchorHwnd = 0;
        insertIndex = null;
        if (!WindowEligibilityInspector.EvaluateEligibility(draggedHwnd, _ownPid, _getExcluded()).IsEligible) { return false; }
        anchorHwnd = target.ExistingGroupId is { } gid
            ? _getState().FindGroupById(gid)?.ActiveWindow.Hwnd ?? 0
            : target.Hwnd;
        if (anchorHwnd == 0 || anchorHwnd == draggedHwnd) { return false; }
        if (target.ExistingGroupId is { } stripGid && _getStrips().TryGetValue(stripGid, out ITabStrip? strip))
        {
            insertIndex = ComputeStripInsertIndex(strip, cursorX, target.TargetBounds, target.TargetDpi);
        }
        return true;
    }

    private bool CanCompleteSession(DragSession session, nint hwnd, WindowIdentity id) =>
        session.Source == id
        && !session.CancelledByEscape
        && session.IsMouseDrag
        && !_isPaused()
        && WindowEligibilityInspector.IsModifierDown(_getModifier())
        && !IsResizeGesture(session)
        && WindowInspector.TryGetIdentity(hwnd) == id;

    public void HidePreview() => ClearPreviewAndHighlight();

    private DropTargetCandidate? ScanCandidate(int x, int y, WindowIdentity source)
    {
        Dictionary<nint, Guid> stripMap = BuildStripMap();
        DropTargetCandidate? raw = WindowDropScanner.FindDropTarget(
            x, y, source.Hwnd, _preview.Hwnd, stripMap, _ownPid, _getExcluded(), _getState().StripGapDips, _isOnCurrentDesktop);
        if (raw is not { } candidate) { return null; }

        Guid? targetGroupId = candidate.ExistingGroupId ?? _getState().FindGroupByWindow(WindowInspector.TryGetIdentity(candidate.Hwnd) ?? default)?.Id;
        if (targetGroupId is { } gid && IsInCooldown(source, gid)) { return null; }
        return candidate;
    }

    private void UpdateHoverAndPreview(DragSession session, DropTargetCandidate? candidate, int cursorX)
    {
        if (candidate is not { } target)
        {
            _active = session with { Candidate = null, HoverKeyHwnd = 0 };
            ClearPreviewAndHighlight();
            return;
        }

        long now = Environment.TickCount64;
        long hoverStart = session.HoverKeyHwnd == target.Hwnd ? session.HoverStartTickMs : now;
        _active = session with { Candidate = target, HoverKeyHwnd = target.Hwnd, HoverStartTickMs = hoverStart };
        if (now - hoverStart < HoverDwellMs) { return; }

        if (target.ExistingGroupId is { } groupId && _getStrips().TryGetValue(groupId, out ITabStrip? strip))
        {
            _preview.Hide();
            int insertIndex = ComputeStripInsertIndex(strip, cursorX, target.TargetBounds, target.TargetDpi);
            _active = _active with { InsertIndex = insertIndex };
            HighlightExistingStrip(groupId, strip, insertIndex);
            return;
        }

        ClearStripHighlight();
        string incomingTitle = WindowInspector.GetWindowTitle(session.Source.Hwnd);
        if (string.IsNullOrWhiteSpace(incomingTitle)) { incomingTitle = "Tab"; }
        string label = target.IsRefused
            ? (target.RefusedReason == WindowExclusionReason.Elevated ? "Can't group: runs as administrator" : "Can't group: excluded in settings")
            : $"+ Group \"{incomingTitle}\"";
        StripPlacementResult place = StripGeometry.ComputeDocked(target.TargetBounds, target.TargetWorkArea, target.TargetDpi, _getState().StripGapDips);
        _preview.Show(place.StripRect, target.TargetDpi, label, target.IsRefused, session.Source.Hwnd);
    }

    private void HighlightExistingStrip(Guid groupId, ITabStrip strip, int insertIndex)
    {
        if (_highlightedStripGroup is { } prev && prev != groupId) { ClearStripHighlight(); }
        _highlightedStripGroup = groupId;
        strip.SetDropInsertIndex(insertIndex);
    }

    private int ComputeStripInsertIndex(ITabStrip strip, int cursorX, PixelRect stripBounds, uint dpi)
    {
        OverflowLayoutResult ov = strip.CurrentOverflow;
        float scale = (dpi == 0 ? DpiScale.BaselineDpi : dpi) / (float)DpiScale.BaselineDpi;
        int slot = (int)Math.Round(((cursorX - stripBounds.Left) - (StripOverflowLayout.OuterPaddingDip * scale)) / Math.Max(1f, ov.TabWidthPx + (StripOverflowLayout.TabGapDip * scale)));
        int total = _getState().FindGroupByWindow(WindowInspector.TryGetIdentity(strip.Hwnd) ?? default)?.Members.Count
            ?? (ov.VisibleStart + ov.VisibleCount + ov.HiddenCount);
        return Math.Clamp(ov.VisibleStart + slot, 0, Math.Max(0, total));
    }

    private void ClearPreviewAndHighlight()
    {
        _preview.Hide();
        ClearStripHighlight();
    }

    private void ClearStripHighlight()
    {
        if (_highlightedStripGroup is { } gid && _getStrips().TryGetValue(gid, out ITabStrip? strip))
        {
            strip.SetDropInsertIndex(null);
        }

        _highlightedStripGroup = null;
    }

    private Dictionary<nint, Guid> BuildStripMap()
    {
        Dictionary<nint, Guid> map = [];
        foreach ((Guid gid, ITabStrip strip) in _getStrips()) { map[strip.Hwnd] = gid; }
        return map;
    }

    private static bool IsResizeGesture(DragSession session)
    {
        PixelRect? now = WindowInspector.TryGetExtendedFrameBounds(session.Source.Hwnd);
        if (now is not { } r) { return false; }
        uint currentDpi = WindowInspector.GetWindowDpi(session.Source.Hwnd);
        // Compare logical DIP dimensions so dragging across different monitor DPI scales is not mistaken for a resize.
        double startDipW = r.Width * (DpiScale.BaselineDpi / (double)(currentDpi == 0 ? DpiScale.BaselineDpi : currentDpi));
        double origDipW = session.StartBounds.Width * (DpiScale.BaselineDpi / (double)(session.StartDpi == 0 ? DpiScale.BaselineDpi : session.StartDpi));
        double startDipH = r.Height * (DpiScale.BaselineDpi / (double)(currentDpi == 0 ? DpiScale.BaselineDpi : currentDpi));
        double origDipH = session.StartBounds.Height * (DpiScale.BaselineDpi / (double)(session.StartDpi == 0 ? DpiScale.BaselineDpi : session.StartDpi));
        return Math.Abs(startDipW - origDipW) > 4.0 || Math.Abs(startDipH - origDipH) > 4.0;
    }

    private bool IsInCooldown(WindowIdentity source, Guid groupId)
    {
        long now = Environment.TickCount64;
        if (!_cooldowns.TryGetValue((source, groupId), out long expires)) { return false; }
        if (now >= expires) { _cooldowns.Remove((source, groupId)); return false; }
        return true;
    }
}
