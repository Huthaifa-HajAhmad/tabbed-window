using TabbedWindow.Core;

namespace TabbedWindow.Strip;

/// <summary>
/// Tracks pointer-drag gestures inside a tab strip: horizontal tab reorder (6 DIP),
/// vertical tear-off (24 DIP with 12 DIP return hysteresis), empty-space move, and middle-click close.
/// </summary>
internal sealed class StripInteractionState
{
    public const int ReorderThresholdDip = 6;
    public const int TearOffThresholdDip = 24;
    public const int TearOffReturnDip = 12;
    public const int MoveDragThresholdDip = 4;

    public int PressedTabIndex { get; set; } = -1;
    public int PressedCloseIndex { get; set; } = -1;
    public int PressedMiddleIndex { get; set; } = -1;
    public int StartX { get; set; }
    public int StartY { get; set; }
    public bool DraggingEmpty { get; set; }
    public bool DragEventStarted { get; set; }
    public bool IsReordering { get; set; }
    public bool IsTearingOff { get; set; }
    public int? ReorderInsertIndex { get; set; }

    public void Reset()
    {
        PressedTabIndex = -1;
        PressedCloseIndex = -1;
        PressedMiddleIndex = -1;
        DraggingEmpty = false;
        DragEventStarted = false;
        IsReordering = false;
        IsTearingOff = false;
        ReorderInsertIndex = null;
    }

    public bool UpdateTabDrag(int x, int y, OverflowLayoutResult overflow, int totalCount, StripMetrics metrics, bool draggingPinned = false, int pinnedCount = 0)
    {
        int dx = Math.Abs(x - StartX);
        int dy = Math.Abs(y - StartY);
        int tearOffPx = DpiScale.DipToPixels(TearOffThresholdDip, metrics.Dpi);
        int returnPx = DpiScale.DipToPixels(TearOffReturnDip, metrics.Dpi);
        int reorderPx = DpiScale.DipToPixels(ReorderThresholdDip, metrics.Dpi);

        if (dy >= tearOffPx && !draggingPinned)
        {
            IsTearingOff = true;
            IsReordering = false;
            ReorderInsertIndex = null;
            return true;
        }

        if (IsTearingOff && dy <= returnPx)
        {
            IsTearingOff = false;
        }

        if (!IsTearingOff && (IsReordering || dx >= reorderPx))
        {
            IsReordering = true;
            ReorderInsertIndex = StripLayout.ComputeInsertIndex(x, overflow, totalCount, metrics, draggingPinned, pinnedCount);
            return true;
        }

        return false;
    }
}
