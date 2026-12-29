using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;
using WindowsTabber.Core;

namespace WindowsTabber.Strip;

/// <summary>
/// Plain Win32 non-activating popup window hosting a Windows.UI.Composition tab strip.
/// Supports horizontal reorder, vertical tear-off, middle-click close, overflow picker button,
/// inline notices, and live High Contrast / reduced-motion theme refreshes.
/// </summary>
public sealed unsafe class NativeStripWindow : ITabStrip
{
    private const uint WmMouseActivate = 0x0021, WmEraseBkgnd = 0x0014, WmSize = 0x0005, WmMouseMove = 0x0200, WmMouseLeave = 0x02A3;
    private const uint WmLButtonDown = 0x0201, WmLButtonUp = 0x0202, WmLButtonDblClk = 0x0203, WmRButtonUp = 0x0205;
    private const uint WmMButtonDown = 0x0207, WmMButtonUp = 0x0208, WmCaptureChanged = 0x0215;
    private const uint WmDpiChanged = 0x02E0, WmGetObject = 0x003D, WmSettingChange = 0x001A, WmThemeChanged = 0x031A, WmSysColorChange = 0x0015, WmDestroy = 0x0002;
    private const int MaNoActivate = 3;

    private static readonly Dictionary<nint, NativeStripWindow> s_instances = [];
    private readonly DispatcherQueueHost _host;
    private readonly CompositionStripRenderer _renderer;
    private readonly StripAutomationHost _automation;
    private readonly StripInteractionState _drag = new();
    private readonly nint _hwnd;
    private TabStripViewModel _viewModel = new(Guid.Empty, [], false);
    private uint _dpi = DpiScale.BaselineDpi;
    private int _widthPx, _heightPx;
    private StripVisualOptions _visualOptions = StripVisualOptions.Default;
    private bool _trackingLeave, _disposed;

    public nint Hwnd => _hwnd;
    public BackdropTier ActiveBackdropTier => _renderer.ActiveBackdropTier;
    public BackdropResult LastBackdropResult { get; private set; }
    public OverflowLayoutResult CurrentOverflow => _renderer.CurrentOverflow;

    public event Action<WindowIdentity>? TabSelected;
    public event Action<WindowIdentity>? TabCloseRequested;
    public event Action<WindowIdentity>? TabDetachRequested;
    public event Action<WindowIdentity, int, int>? TabTearOffRequested;
    public event Action<WindowIdentity, int>? TabReorderRequested;
    public event Action<WindowIdentity, TabContextAction, string?>? TabContextActionRequested;
    public event Action<PixelRect>? OverflowRequested;
    public event Action? MaximizeToggleRequested;
    public event Action<int, int>? StripDragStarted;
    public event Action<int, int>? StripDragMoved;
    public event Action? StripDragEnded;

    public NativeStripWindow(DispatcherQueueHost host, PixelRect initialBounds, uint dpi, BackdropTier backdropTier = BackdropTier.SystemTransient)
    {
        _host = host;
        _dpi = dpi == 0 ? DpiScale.BaselineDpi : dpi;
        _widthPx = Math.Max(1, initialBounds.Width);
        _heightPx = Math.Max(1, initialBounds.Height);
        _visualOptions = StripVisualOptions.Default with { BackdropTier = backdropTier };

        StripWindowInterop.EnsureClassRegistered(&WndProc);
        _hwnd = StripWindowInterop.CreateStripHwnd(initialBounds);
        try
        {
            _renderer = new CompositionStripRenderer(_host, _hwnd);
            _automation = new StripAutomationHost(_hwnd, new StripAutomationCallbacks(
                i => StripWindowInterop.ToScreenRect(_hwnd, _renderer.GetTabRectPixels(i)),
                i => StripWindowInterop.ToScreenRect(_hwnd, _renderer.GetCloseRectPixels(i)),
                GetOverflowButtonScreenRect,
                () => _renderer.CurrentOverflow.ShowOverflowButton ? _renderer.CurrentOverflow.HiddenCount : 0,
                id => TabSelected?.Invoke(id),
                id => TabCloseRequested?.Invoke(id),
                () => OverflowRequested?.Invoke(GetOverflowButtonScreenRect())));
            s_instances[_hwnd] = this;
            _renderer.Resize(_widthPx, _heightPx, _dpi);
            LastBackdropResult = _renderer.ApplyBackdrop(_hwnd, backdropTier);
        }
        catch { Dispose(); throw; }
    }

    public void UpdateState(TabStripViewModel viewModel)
    {
        _viewModel = viewModel;
        _renderer.UpdateModel(viewModel);
        _automation.UpdateModel(viewModel);
        for (int i = 0; i < viewModel.Items.Count; i++)
        {
            if (viewModel.Items[i].IsActive) { _automation.RaiseSelectionChanged(i); break; }
        }
    }

    public void SetBounds(PixelRect bounds, uint dpi)
    {
        _dpi = dpi == 0 ? DpiScale.BaselineDpi : dpi;
        _widthPx = Math.Max(1, bounds.Width);
        _heightPx = Math.Max(1, bounds.Height);
        PInvoke.SetWindowPos((HWND)_hwnd, HWND.Null, bounds.Left, bounds.Top, _widthPx, _heightPx,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
        _renderer.Resize(_widthPx, _heightPx, _dpi);
    }

    public void SetZOrderAbove(nint anchorHwnd) => StripWindowInterop.SetZOrderAbove(_hwnd, anchorHwnd);

    public void SetVisible(bool visible) =>
        PInvoke.SetWindowPos((HWND)_hwnd, HWND.Null, 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER | (visible ? SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW : SET_WINDOW_POS_FLAGS.SWP_HIDEWINDOW));

    public void SetBackdropTier(BackdropTier tier) { _visualOptions = _visualOptions with { BackdropTier = tier }; LastBackdropResult = _renderer.ApplyVisualOptions(_hwnd, _visualOptions); }
    public void ApplyVisualOptions(StripVisualOptions options) { _visualOptions = options; LastBackdropResult = _renderer.ApplyVisualOptions(_hwnd, options); }
    public void SetDropInsertIndex(int? index) => _renderer.SetDropInsertIndex(index);
    public void ShowNotice(string message, int durationMs = 2000) { _renderer.ShowNotice(message, durationMs); _automation.RaiseNotice(message); }
    public void ClearExpiredNotice() => _renderer.ClearExpiredNotice();
    public void SetIconBitmap(string iconKey, IconBitmapData? bitmap) => _renderer.SetIconBitmap(iconKey, bitmap);
    public PixelRect GetOverflowButtonScreenRect() => StripWindowInterop.ToScreenRect(_hwnd, _renderer.GetOverflowButtonRectPixels());
    public (WindowIdentity Identity, PixelRect TabScreenRect)? GetHoveredInactiveTabForPreview(long minDwellMs) => _renderer.GetHoveredInactiveTabForPreview(_hwnd, minDwellMs);
    public void CancelHoverPreview() => _renderer.CancelHoverPreview();
    public int ComputeDropInsertIndex(int clientX) => _renderer.ComputeDropInsertIndex(clientX);

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        s_instances.Remove(_hwnd);
        _automation?.Disconnect();
        _renderer?.Dispose();
        if (_hwnd != 0) { PInvoke.DestroyWindow((HWND)_hwnd); }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT WndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        try { return s_instances.TryGetValue((nint)hwnd.Value, out NativeStripWindow? self) ? self.HandleMessage(hwnd, msg, wParam, lParam) : PInvoke.DefWindowProc(hwnd, msg, wParam, lParam); }
        catch (Exception ex) { System.Diagnostics.Trace.WriteLine($"NativeStripWindow WndProc error: {ex.Message}"); return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam); }
    }

    private LRESULT HandleMessage(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        if (TryHandlePointerMessage(msg, lParam)) { return default; }
        switch (msg)
        {
            case WmMouseActivate: return (LRESULT)MaNoActivate;
            case WmEraseBkgnd: return (LRESULT)1;
            case WmGetObject: return _automation.HandleWmGetObject(wParam, lParam);
            case WmSettingChange or WmThemeChanged or WmSysColorChange:
                LastBackdropResult = _renderer.ApplyVisualOptions(_hwnd, _visualOptions);
                return default;
            case WmSize:
                _widthPx = Math.Max(1, (int)unchecked((short)(lParam.Value & 0xFFFF)));
                _heightPx = Math.Max(1, (int)unchecked((short)((lParam.Value >> 16) & 0xFFFF)));
                _renderer.Resize(_widthPx, _heightPx, _dpi);
                return default;
            case WmDpiChanged:
                _dpi = (uint)(wParam.Value & 0xFFFF);
                _renderer.Resize(_widthPx, _heightPx, _dpi);
                return default;
            case WmDestroy:
                if (!_disposed) { _disposed = true; s_instances.Remove(_hwnd); _automation?.Disconnect(); _renderer?.Dispose(); }
                return default;
            default: return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
        }
    }

    private bool TryHandlePointerMessage(uint msg, LPARAM lParam)
    {
        switch (msg)
        {
            case WmMouseMove: HandleMouseMove(lParam); return true;
            case WmMouseLeave: _trackingLeave = false; _renderer.SetHover(-1, false, false); return true;
            case WmLButtonDown: HandleLeftDown(lParam); return true;
            case WmLButtonUp: HandleLeftUp(lParam); return true;
            case WmRButtonUp: HandleRightUp(lParam); return true;
            case WmMButtonDown: HandleMiddleDown(lParam); return true;
            case WmMButtonUp: HandleMiddleUp(lParam); return true;
            case WmLButtonDblClk: MaximizeToggleRequested?.Invoke(); return true;
            case WmCaptureChanged: HandleCaptureChanged(); return true;
            default: return false;
        }
    }

    private static (int X, int Y) UnpackPoint(LPARAM lp) => (unchecked((short)(lp.Value & 0xFFFF)), unchecked((short)((lp.Value >> 16) & 0xFFFF)));

    private void HandleMouseMove(LPARAM lParam)
    {
        if (!_trackingLeave) { TRACKMOUSEEVENT tme = new() { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = TRACKMOUSEEVENT_FLAGS.TME_LEAVE, hwndTrack = (HWND)_hwnd }; PInvoke.TrackMouseEvent(&tme); _trackingLeave = true; }
        (int x, int y) = UnpackPoint(lParam);
        if (_drag.DraggingEmpty) { HandleEmptyDragMove(x, y); return; }
        if (_drag.PressedTabIndex >= 0)
        {
            bool pinned = _viewModel.Items[_drag.PressedTabIndex].IsPinned;
            int pinCount = _viewModel.Items.TakeWhile(m => m.IsPinned).Count();
            if (_drag.UpdateTabDrag(x, y, _renderer.CurrentOverflow, _viewModel.Items.Count, _dpi, pinned, pinCount)) { _renderer.SetReorderInsertIndex(_drag.ReorderInsertIndex); }
            return;
        }
        StripHitResult hit = _renderer.HitTest(x, y);
        _renderer.SetHover(hit.TabIndex, hit.IsCloseButton, hit.IsOverflowButton);
    }

    private void HandleLeftDown(LPARAM lParam)
    {
        (int x, int y) = UnpackPoint(lParam);
        _drag.StartX = x; _drag.StartY = y; _renderer.CancelHoverPreview();
        StripHitResult hit = _renderer.HitTest(x, y);
        if (hit.IsOverflowButton) { OverflowRequested?.Invoke(GetOverflowButtonScreenRect()); return; }
        if (hit.IsEmptySpace) { _drag.DraggingEmpty = true; _drag.DragEventStarted = false; PInvoke.SetCapture((HWND)_hwnd); return; }
        if (hit.TabIndex < 0 || hit.TabIndex >= _viewModel.Items.Count) { return; }
        if (hit.IsCloseButton) { _drag.PressedCloseIndex = hit.TabIndex; PInvoke.SetCapture((HWND)_hwnd); return; }
        _drag.PressedTabIndex = hit.TabIndex; PInvoke.SetCapture((HWND)_hwnd);
        if (_viewModel.Items[hit.TabIndex].IsActive) { TabSelected?.Invoke(_viewModel.Items[hit.TabIndex].Identity); }
    }

    private void HandleLeftUp(LPARAM lParam)
    {
        (int x, int y) = UnpackPoint(lParam);
        if (_drag.DraggingEmpty) { bool s = _drag.DragEventStarted; _drag.Reset(); PInvoke.ReleaseCapture(); if (s) { StripDragEnded?.Invoke(); } return; }
        if (_drag.PressedCloseIndex >= 0) { int idx = _drag.PressedCloseIndex; _drag.Reset(); PInvoke.ReleaseCapture(); StripHitResult hit = _renderer.HitTest(x, y); if (hit.IsCloseButton && hit.TabIndex == idx && idx < _viewModel.Items.Count) { TabCloseRequested?.Invoke(_viewModel.Items[idx].Identity); } return; }
        if (_drag.PressedTabIndex >= 0) { FinishTabDrag(x, y); }
    }

    private void FinishTabDrag(int clientX, int clientY)
    {
        int index = _drag.PressedTabIndex;
        bool tearOff = _drag.IsTearingOff;
        bool reorder = _drag.IsReordering;
        int? insert = _drag.ReorderInsertIndex;
        _drag.Reset();
        _renderer.SetReorderInsertIndex(null);
        PInvoke.ReleaseCapture();
        if (index < 0 || index >= _viewModel.Items.Count) { return; }

        WindowIdentity id = _viewModel.Items[index].Identity;
        if (tearOff)
        {
            System.Drawing.Point pt = new(clientX, clientY);
            PInvoke.ClientToScreen((HWND)_hwnd, &pt);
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
        if (hit.TabIndex < 0 || hit.TabIndex >= _viewModel.Items.Count) { return; }
        TabStripItem item = _viewModel.Items[hit.TabIndex];
        System.Drawing.Point pt = new(x, y); PInvoke.ClientToScreen((HWND)_hwnd, &pt); _renderer.CancelHoverPreview();
        if (StripTabContextMenu.Show(_hwnd, pt.X, pt.Y, item) is { } chosen) { TabContextActionRequested?.Invoke(item.Identity, chosen.Action, chosen.Argument); }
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
        if (started) { StripDragEnded?.Invoke(); }
    }
}
