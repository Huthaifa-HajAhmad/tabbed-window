using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;
using TabbedWindow.Core;

namespace TabbedWindow.Platform;

/// <summary>
/// Enumerates visible top-level windows in Z-order (front-to-back window stacking order)
/// for live Ctrl+drag drop targets and the "Group with..." picker.
/// Filters by geometry and visibility before opening process tokens.
/// </summary>
public static unsafe class WindowDropScanner
{
    public static DropTargetCandidate? FindDropTarget(
        int x,
        int y,
        nint draggedHwnd,
        nint previewHwnd,
        IReadOnlyDictionary<nint, Guid> stripHwndToGroup,
        uint ownPid,
        IReadOnlyList<string> excludedProcesses,
        int stripGapDips,
        Func<nint, bool>? isOnCurrentDesktop = null,
        int stripHeightDips = StripGeometry.StripHeightDips,
        IReadOnlySet<nint>? ownGroupHwnds = null)
    {
        DropScanState scan = new(x, y, draggedHwnd, previewHwnd, stripHwndToGroup, ownPid, excludedProcesses, stripGapDips, isOnCurrentDesktop, stripHeightDips, ownGroupHwnds);
        GCHandle handle = GCHandle.Alloc(scan);
        try { _ = PInvoke.EnumWindows(&EnumDropCallback, GCHandle.ToIntPtr(handle)); }
        finally { handle.Free(); }
        return scan.Result;
    }

    public static List<GroupableWindowInfo> EnumerateGroupableWindows(
        nint excludeHwnd,
        uint ownPid,
        IReadOnlyList<string> excludedProcesses,
        Func<nint, bool>? isOnCurrentDesktop = null)
    {
        EnumListState state = new(excludeHwnd, ownPid, excludedProcesses, isOnCurrentDesktop);
        GCHandle handle = GCHandle.Alloc(state);
        try { _ = PInvoke.EnumWindows(&EnumGroupableCallback, GCHandle.ToIntPtr(handle)); }
        finally { handle.Free(); }
        return state.Items;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static BOOL EnumDropCallback(HWND hwnd, LPARAM lParam)
    {
        try
        {
            DropScanState scan = (DropScanState)GCHandle.FromIntPtr(lParam.Value).Target!;
            return scan.Visit((nint)hwnd.Value);
        }
        catch { return true; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static BOOL EnumGroupableCallback(HWND hwnd, LPARAM lParam)
    {
        try
        {
            EnumListState state = (EnumListState)GCHandle.FromIntPtr(lParam.Value).Target!;
            state.Visit((nint)hwnd.Value);
            return true;
        }
        catch { return true; }
    }

    private sealed class DropScanState(
        int x, int y, nint dragged, nint preview,
        IReadOnlyDictionary<nint, Guid> strips, uint ownPid,
        IReadOnlyList<string> excluded, int gapDips, Func<nint, bool>? onDesktop, int heightDips, IReadOnlySet<nint>? ownGroup)
    {
        public DropTargetCandidate? Result { get; private set; }

        public BOOL Visit(nint hwnd)
        {
            if (hwnd == dragged || hwnd == preview || !WindowInspector.IsWindowVisible(hwnd) || WindowInspector.IsWindowMinimized(hwnd)) { return true; }
            // The windows of its own group move together with the dragged window, so they never hide a target.
            if (ownGroup?.Contains(hwnd) == true) { return true; }
            if (TryHitStrip(hwnd, out bool stopScan)) { return !stopScan; }
            if (WindowEligibilityInspector.IsCloaked(hwnd) || (onDesktop is not null && !onDesktop(hwnd))) { return true; }
            if (ShouldSkipAsNonObstruction(hwnd, ownPid)) { return true; }
            return EvaluateWindowBounds(hwnd);
        }

        private bool TryHitStrip(nint hwnd, out bool stopScan)
        {
            stopScan = false;
            if (!strips.TryGetValue(hwnd, out Guid groupId)) { return false; }
            if (WindowInspector.TryGetExtendedFrameBounds(hwnd) is not { } stripRect || !stripRect.Contains(x, y)) { return true; }
            Result = new DropTargetCandidate(hwnd, groupId, false, WindowExclusionReason.None, stripRect, WindowInspector.GetWindowDpi(hwnd), WindowInspector.GetMonitorWorkArea(hwnd));
            stopScan = true;
            return true;
        }

        private BOOL EvaluateWindowBounds(nint hwnd)
        {
            if (WindowInspector.TryGetExtendedFrameBounds(hwnd) is not { } bounds || bounds.IsEmpty) { return true; }
            uint dpi = WindowInspector.GetWindowDpi(hwnd);
            bool inTopZone = StripGeometry.IsDropInTopZone(bounds, x, y, dpi, gapDips, heightDips);
            if (!inTopZone) { return !bounds.Contains(x, y); } // Opaque window body obstructs anything behind it.
            return EvaluateTopZoneTarget(hwnd, bounds, dpi);
        }

        private BOOL EvaluateTopZoneTarget(nint hwnd, PixelRect bounds, uint dpi)
        {
            WindowEligibilityResult elig = WindowEligibilityInspector.EvaluateEligibility(hwnd, ownPid, excluded);
            if (elig.IsEligible)
            {
                Result = new DropTargetCandidate(hwnd, null, false, WindowExclusionReason.None, bounds, dpi, WindowInspector.GetMonitorWorkArea(hwnd));
                return false;
            }
            if (elig.Reason is WindowExclusionReason.Elevated or WindowExclusionReason.ExcludedProcess)
            {
                Result = new DropTargetCandidate(hwnd, null, true, elig.Reason, bounds, dpi, WindowInspector.GetMonitorWorkArea(hwnd));
                return false;
            }
            return true;
        }

        private static bool ShouldSkipAsNonObstruction(nint hwnd, uint ownPid)
        {
            uint pid = 0;
            if (PInvoke.GetWindowThreadProcessId((HWND)hwnd, &pid) == 0 || pid == ownPid) { return true; }
            int style = PInvoke.GetWindowLong((HWND)hwnd, WINDOW_LONG_PTR_INDEX.GWL_STYLE);
            int exStyle = PInvoke.GetWindowLong((HWND)hwnd, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
            if ((style & (int)WINDOW_STYLE.WS_CHILD) != 0) { return true; }
            const int ignoreEx = (int)(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_TRANSPARENT | WINDOW_EX_STYLE.WS_EX_NOACTIVATE);
            if ((exStyle & ignoreEx) != 0) { return true; }
            return !PInvoke.GetWindow((HWND)hwnd, GET_WINDOW_CMD.GW_OWNER).IsNull;
        }
    }

    private sealed class EnumListState(nint exclude, uint ownPid, IReadOnlyList<string> excluded, Func<nint, bool>? onDesktop)
    {
        public List<GroupableWindowInfo> Items { get; } = [];

        public void Visit(nint hwnd)
        {
            if (hwnd == exclude || !WindowInspector.IsWindowVisible(hwnd)) { return; }
            if (onDesktop is not null && !onDesktop(hwnd)) { return; }
            WindowEligibilityResult elig = WindowEligibilityInspector.EvaluateEligibility(hwnd, ownPid, excluded);
            if (!elig.IsEligible) { return; }
            WindowIdentity? id = WindowInspector.TryGetIdentity(hwnd);
            PixelRect? bounds = WindowInspector.TryGetExtendedFrameBounds(hwnd);
            if (id is null || bounds is null) { return; }
            Items.Add(new GroupableWindowInfo(
                id.Value,
                WindowInspector.GetWindowTitle(hwnd),
                elig.ProcessName ?? string.Empty,
                bounds.Value,
                WindowInspector.GetWindowDpi(hwnd),
                WindowInspector.GetMonitorWorkArea(hwnd),
                WindowEligibilityInspector.TryGetProcessPath(hwnd)));
        }
    }
}
