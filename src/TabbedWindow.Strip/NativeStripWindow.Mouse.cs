using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using TabbedWindow.Core;
using static TabbedWindow.Strip.StripMessages;

namespace TabbedWindow.Strip;

/// <summary>Mouse part of the strip: click, close, reorder, tear off, and dragging the whole group.</summary>
public sealed unsafe partial class NativeStripWindow
{
    private bool TryHandlePointerMessage(uint msg, LPARAM lParam)
    {
        switch (msg)
        {
            case WmMouseMove: HandleMouseMove(lParam); return true;
            case WmMouseLeave: _trackingLeave = false; _renderer.SetHover(StripHitResult.Nothing); return true;
            case WmLButtonDown: HandleLeftDown(lParam); return true;
            case WmLButtonUp: HandleLeftUp(lParam); return true;
            case WmRButtonUp: HandleRightUp(lParam); return true;
            case WmMButtonDown: HandleMiddleDown(lParam); return true;
            case WmMButtonUp: HandleMiddleUp(lParam); return true;
            case WmLButtonDblClk: HandleDoubleClick(lParam); return true;
            case WmCaptureChanged: HandleCaptureChanged(); return true;
            default: return false;
        }
    }

    private static (int X, int Y) UnpackPoint(LPARAM lp) => (unchecked((short)(lp.Value & 0xFFFF)), unchecked((short)((lp.Value >> 16) & 0xFFFF)));

    // Pressed tabs are remembered by position. When another tab moves to that position, the press must not act on it.
    private void LetGoOfMovedTab(TabStripViewModel next)
    {
        int pressed = Math.Max(_drag.PressedTabIndex, Math.Max(_drag.PressedCloseIndex, _drag.PressedMiddleIndex));
        if (pressed < 0) { return; }
        if (pressed >= next.Items.Count || next.Items[pressed].Identity != _viewModel.Items[pressed].Identity) { PInvoke.ReleaseCapture(); }
    }

    private void HandleMouseMove(LPARAM lParam)
    {
        if (!_trackingLeave) { TRACKMOUSEEVENT tme = new() { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = TRACKMOUSEEVENT_FLAGS.TME_LEAVE, hwndTrack = (HWND)_hwnd }; PInvoke.TrackMouseEvent(&tme); _trackingLeave = true; }
        (int x, int y) = UnpackPoint(lParam);
        if (_drag.DraggingEmpty) { HandleEmptyDragMove(x, y); return; }
        if (_drag.PressedTabIndex >= 0)
        {
            bool pinned = _viewModel.Items[_drag.PressedTabIndex].IsPinned;
            int pinCount = _viewModel.Items.TakeWhile(m => m.IsPinned).Count();
            if (_drag.UpdateTabDrag(x, y, _renderer.CurrentOverflow, _viewModel.Items.Count, _renderer.Metrics, pinned, pinCount)) { _renderer.SetReorderInsertIndex(_drag.ReorderInsertIndex); }
            ReportTabDragOutside(x, y);
            return;
        }
        _renderer.SetHover(_renderer.HitTest(x, y));
    }

    private void HandleLeftDown(LPARAM lParam)
    {
        (int x, int y) = UnpackPoint(lParam);
        _drag.StartX = x; _drag.StartY = y; _renderer.CancelHoverPreview();
        StripHitResult hit = _renderer.HitTest(x, y);
        if (TryPressButton(hit)) { return; }
        if (hit.IsEmptySpace) { _drag.DraggingEmpty = true; _drag.DragEventStarted = false; PInvoke.SetCapture((HWND)_hwnd); return; }
        if (hit.TabIndex < 0 || hit.TabIndex >= _viewModel.Items.Count) { return; }
        if (hit.IsCloseButton) { _drag.PressedCloseIndex = hit.TabIndex; PInvoke.SetCapture((HWND)_hwnd); return; }
        _drag.PressedTabIndex = hit.TabIndex; PInvoke.SetCapture((HWND)_hwnd);
        if (_viewModel.Items[hit.TabIndex].IsActive) { TabSelected?.Invoke(_viewModel.Items[hit.TabIndex].Identity); }
    }

    private bool TryPressButton(StripHitResult hit)
    {
        if (hit.IsOverflowButton) { RequestGroupAction(GroupAction.ShowAllTabs); }
        else if (hit.IsAddButton) { RequestGroupAction(GroupAction.AddWindow); }
        return hit.IsOverflowButton || hit.IsAddButton;
    }

    // Windows reports a fast second click as a double click. On a button it is just another click.
    private void HandleDoubleClick(LPARAM lParam)
    {
        (int x, int y) = UnpackPoint(lParam);
        StripHitResult hit = _renderer.HitTest(x, y);
        if (hit.IsCloseButton) { HandleLeftDown(lParam); }
        else if (!TryPressButton(hit)) { MaximizeToggleRequested?.Invoke(); }
    }

    private void RequestGroupAction(GroupAction action, PixelRect? anchor = null)
    {
        _renderer.CancelHoverPreview();
        if (action == GroupAction.ToggleMaximize) { MaximizeToggleRequested?.Invoke(); return; }
        GroupActionRequested?.Invoke(action, anchor ?? (action == GroupAction.ShowAllTabs ? GetOverflowButtonScreenRect() : GetAddButtonScreenRect()));
    }

    private void HandleLeftUp(LPARAM lParam)
    {
        (int x, int y) = UnpackPoint(lParam);
        if (_drag.DraggingEmpty) { bool s = _drag.DragEventStarted; _drag.Reset(); PInvoke.ReleaseCapture(); if (s) { StripDragEnded?.Invoke(); } return; }
        if (_drag.PressedCloseIndex >= 0) { int idx = _drag.PressedCloseIndex; _drag.Reset(); PInvoke.ReleaseCapture(); StripHitResult hit = _renderer.HitTest(x, y); if (hit.IsCloseButton && hit.TabIndex == idx && idx < _viewModel.Items.Count) { TabCloseRequested?.Invoke(_viewModel.Items[idx].Identity); } return; }
        if (_drag.PressedTabIndex >= 0) { FinishTabDrag(x, y); }
    }

    // Pinned tabs never leave their strip.
    private bool IsTabDraggedOutside(int x, int y) =>
        (_drag.IsTearingOff || _drag.IsReordering) && !_viewModel.Items[_drag.PressedTabIndex].IsPinned
        && !new PixelRect(0, 0, _widthPx, _heightPx).Contains(x, y);

    private void ReportTabDragOutside(int x, int y)
    {
        if (!IsTabDraggedOutside(x, y)) { TabDragOutsideEnded?.Invoke(); return; }
        System.Drawing.Point pt = new(x, y);
        PInvoke.ClientToScreen((HWND)_hwnd, &pt);
        TabDraggedOutside?.Invoke(_viewModel.Items[_drag.PressedTabIndex].Identity, pt.X, pt.Y);
    }

    private void FinishTabDrag(int clientX, int clientY)
    {
        bool isOutside = IsTabDraggedOutside(clientX, clientY);
        int index = _drag.PressedTabIndex;
        bool tearOff = _drag.IsTearingOff;
        bool reorder = _drag.IsReordering;
        int? insert = _drag.ReorderInsertIndex;
        _drag.Reset();
        _renderer.SetReorderInsertIndex(null);
        PInvoke.ReleaseCapture();
        if (index < 0 || index >= _viewModel.Items.Count) { return; }

        WindowIdentity id = _viewModel.Items[index].Identity;
        System.Drawing.Point pt = new(clientX, clientY);
        PInvoke.ClientToScreen((HWND)_hwnd, &pt);
        if (isOutside && TabDropHandler?.Invoke(id, pt.X, pt.Y) == true) { return; }
        if (tearOff)
        {
            if (TabTearOffRequested is not null) { TabTearOffRequested.Invoke(id, pt.X, pt.Y); }
            else { TabDetachRequested?.Invoke(id); }
        }
        else if (reorder && insert is { } rawTarget)
        {
            int newIndex = rawTarget > index ? rawTarget - 1 : rawTarget;
            if (newIndex != index) { TabReorderRequested?.Invoke(id, Math.Clamp(newIndex, 0, _viewModel.Items.Count - 1)); }
        }
        else if (!_viewModel.Items[index].IsActive)
        {
            TabSelected?.Invoke(id);
        }
    }

    private void HandleMiddleDown(LPARAM lParam)
    {
        (int x, int y) = UnpackPoint(lParam);
        StripHitResult hit = _renderer.HitTest(x, y);
        if (hit.TabIndex >= 0 && hit.TabIndex < _viewModel.Items.Count) { _drag.PressedMiddleIndex = hit.TabIndex; PInvoke.SetCapture((HWND)_hwnd); }
    }

    private void HandleMiddleUp(LPARAM lParam)
    {
        if (_drag.PressedMiddleIndex < 0) { return; }
        int idx = _drag.PressedMiddleIndex; _drag.PressedMiddleIndex = -1; PInvoke.ReleaseCapture();
        (int x, int y) = UnpackPoint(lParam);
        StripHitResult hit = _renderer.HitTest(x, y);
        if (hit.TabIndex == idx && idx < _viewModel.Items.Count) { TabStripItem item = _viewModel.Items[idx]; if (item.IsPinned) { ShowNotice("Tab is pinned — unpin to close", 1800); return; } TabCloseRequested?.Invoke(item.Identity); }
    }

    private void HandleRightUp(LPARAM lParam)
    {
        (int x, int y) = UnpackPoint(lParam);
        StripHitResult hit = _renderer.HitTest(x, y);
        if (_viewModel.Items.Count == 0) { return; }
        System.Drawing.Point pt = new(x, y); PInvoke.ClientToScreen((HWND)_hwnd, &pt); _renderer.CancelHoverPreview();
        if (hit.TabIndex < 0 || hit.TabIndex >= _viewModel.Items.Count) { ShowGroupMenu(pt.X, pt.Y); return; }
        TabStripItem item = _viewModel.Items[hit.TabIndex];
        if (StripTabContextMenu.Show(_visualOptions, TitleBarColor, pt.X, pt.Y, item, _viewModel.Items.Any(other => other != item && !other.IsPinned)) is { } chosen && !_disposed) { TabContextActionRequested?.Invoke(item.Identity, chosen.Action, chosen.Argument); }
    }

    // A menu stays open for as long as the user likes. The group, and with it this strip, can end meanwhile.
    // Popups that follow from this menu open where the user clicked.
    private void ShowGroupMenu(int screenX, int screenY)
    {
        PixelRect anchor = StripWindowInterop.ToScreenRect(_hwnd, new PixelRect(0, 0, _widthPx, _heightPx)) with { Left = screenX, Right = screenX + 1 };
        if (StripGroupMenu.Show(_visualOptions, TitleBarColor, screenX, screenY, _viewModel) is { } action && !_disposed) { RequestGroupAction(action, anchor); }
    }

    private void HandleEmptyDragMove(int clientX, int clientY)
    {
        int threshold = DpiScale.DipToPixels(StripInteractionState.MoveDragThresholdDip, _dpi);
        if (!_drag.DragEventStarted && (Math.Abs(clientX - _drag.StartX) >= threshold || Math.Abs(clientY - _drag.StartY) >= threshold))
        {
            _drag.DragEventStarted = true;
            StripDragStarted?.Invoke(_drag.StartX, _drag.StartY);
        }

        if (_drag.DragEventStarted)
        {
            System.Drawing.Point pt = new(clientX, clientY);
            PInvoke.ClientToScreen((HWND)_hwnd, &pt);
            StripDragMoved?.Invoke(pt.X, pt.Y);
        }
    }

    private void HandleCaptureChanged()
    {
        bool started = _drag.DragEventStarted;
        _drag.Reset();
        _renderer.SetReorderInsertIndex(null);
        TabDragOutsideEnded?.Invoke();
        if (started) { StripDragEnded?.Invoke(); }
    }
}
