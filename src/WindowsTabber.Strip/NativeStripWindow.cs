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
/// Uses WS_EX_NOREDIRECTIONBITMAP to eliminate white flash on open and never takes focus.
/// </summary>
public sealed unsafe class NativeStripWindow : ITabStrip
{
    private const uint WmMouseActivate = 0x0021, WmEraseBkgnd = 0x0014, WmSize = 0x0005, WmMouseMove = 0x0200, WmMouseLeave = 0x02A3;
    private const uint WmLButtonDown = 0x0201, WmLButtonUp = 0x0202, WmLButtonDblClk = 0x0203, WmCaptureChanged = 0x0215;
    private const uint WmDpiChanged = 0x02E0, WmGetObject = 0x003D, WmSettingChange = 0x001A, WmDestroy = 0x0002;
    private const int MaNoActivate = 3, DetachDragThresholdDip = 24, MoveDragThresholdDip = 4;

    private static readonly Dictionary<nint, NativeStripWindow> s_instances = [];

    private readonly DispatcherQueueHost _host;
    private readonly CompositionStripRenderer _renderer;
    private readonly StripAutomationHost _automation;
    private readonly nint _hwnd;

    private TabStripViewModel _viewModel = new(Guid.Empty, [], false);
    private uint _dpi = DpiScale.BaselineDpi;
    private int _widthPx, _heightPx;
    private BackdropTier _requestedTier;
    private int _pressedTabIndex = -1, _pressedCloseIndex = -1, _pressedStartX, _pressedStartY;
    private bool _draggingEmpty, _dragEventStarted, _trackingLeave, _disposed;

    public nint Hwnd => _hwnd;
    public BackdropTier ActiveBackdropTier => _renderer.ActiveBackdropTier;
    public BackdropResult LastBackdropResult { get; private set; }

    public event Action<WindowIdentity>? TabSelected;
    public event Action<WindowIdentity>? TabCloseRequested;
    public event Action<WindowIdentity>? TabDetachRequested;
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
        _requestedTier = backdropTier;

        StripWindowInterop.EnsureClassRegistered(&WndProc);
        _hwnd = StripWindowInterop.CreateStripHwnd(initialBounds);
        try
        {
            _renderer = new CompositionStripRenderer(_host, _hwnd);
            _automation = new StripAutomationHost(
                _hwnd,
                index => StripWindowInterop.ToScreenRect(_hwnd, _renderer.GetTabRectPixels(index)),
                index => StripWindowInterop.ToScreenRect(_hwnd, _renderer.GetCloseRectPixels(index)),
                id => TabSelected?.Invoke(id),
                id => TabCloseRequested?.Invoke(id));
            s_instances[_hwnd] = this;
            _renderer.Resize(_widthPx, _heightPx, _dpi);
            LastBackdropResult = _renderer.ApplyBackdrop(_hwnd, backdropTier);
        }
        catch
        {
            Dispose();
            throw;
        }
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
        PInvoke.ShowWindow((HWND)_hwnd, visible ? SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE : SHOW_WINDOW_CMD.SW_HIDE);

    public void SetBackdropTier(BackdropTier tier)
    {
        _requestedTier = tier;
        LastBackdropResult = _renderer.ApplyBackdrop(_hwnd, tier);
    }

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
        switch (msg)
        {
            case WmMouseActivate: return (LRESULT)MaNoActivate;
            case WmEraseBkgnd: return (LRESULT)1;
            case WmGetObject: return _automation.HandleWmGetObject(wParam, lParam);
            case WmSettingChange: LastBackdropResult = _renderer.ApplyBackdrop(_hwnd, _requestedTier); return default;
            case WmMouseMove: HandleMouseMove(lParam); return default;
            case WmMouseLeave: _trackingLeave = false; _renderer.SetHover(-1, false); return default;
            case WmLButtonDown: HandleLeftDown(lParam); return default;
            case WmLButtonUp: HandleLeftUp(lParam); return default;
            case WmLButtonDblClk: MaximizeToggleRequested?.Invoke(); return default;
            case WmCaptureChanged: HandleCaptureChanged(); return default;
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

    private void HandleMouseMove(LPARAM lParam)
    {
        if (!_trackingLeave)
        {
            TRACKMOUSEEVENT tme = new() { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = TRACKMOUSEEVENT_FLAGS.TME_LEAVE, hwndTrack = (HWND)_hwnd };
            PInvoke.TrackMouseEvent(&tme);
            _trackingLeave = true;
        }

        int x = unchecked((short)(lParam.Value & 0xFFFF));
        int y = unchecked((short)((lParam.Value >> 16) & 0xFFFF));
        if (_draggingEmpty)
        {
            HandleEmptyDragMove(x, y);
            return;
        }

        StripHitResult hit = _renderer.HitTest(x, y);
        _renderer.SetHover(hit.TabIndex, hit.IsCloseButton);
    }

    private void HandleLeftDown(LPARAM lParam)
    {
        int x = unchecked((short)(lParam.Value & 0xFFFF));
        int y = unchecked((short)((lParam.Value >> 16) & 0xFFFF));
        _pressedStartX = x;
        _pressedStartY = y;
        StripHitResult hit = _renderer.HitTest(x, y);

        if (hit.IsEmptySpace)
        {
            _draggingEmpty = true;
            _dragEventStarted = false;
            PInvoke.SetCapture((HWND)_hwnd);
            return;
        }

        if (hit.TabIndex < 0 || hit.TabIndex >= _viewModel.Items.Count) { return; }
        if (hit.IsCloseButton) { _pressedCloseIndex = hit.TabIndex; PInvoke.SetCapture((HWND)_hwnd); return; }

        _pressedTabIndex = hit.TabIndex;
        PInvoke.SetCapture((HWND)_hwnd);
        TabSelected?.Invoke(_viewModel.Items[hit.TabIndex].Identity);
    }

    private void HandleLeftUp(LPARAM lParam)
    {
        int x = unchecked((short)(lParam.Value & 0xFFFF));
        int y = unchecked((short)((lParam.Value >> 16) & 0xFFFF));
        if (_draggingEmpty)
        {
            _draggingEmpty = false;
            PInvoke.ReleaseCapture();
            if (_dragEventStarted) { _dragEventStarted = false; StripDragEnded?.Invoke(); }
            return;
        }

        if (_pressedCloseIndex >= 0)
        {
            int idx = _pressedCloseIndex;
            _pressedCloseIndex = -1;
            PInvoke.ReleaseCapture();
            StripHitResult hit = _renderer.HitTest(x, y);
            if (hit.IsCloseButton && hit.TabIndex == idx && idx < _viewModel.Items.Count) { TabCloseRequested?.Invoke(_viewModel.Items[idx].Identity); }
            return;
        }

        if (_pressedTabIndex < 0) { return; }
        int index = _pressedTabIndex;
        _pressedTabIndex = -1;
        PInvoke.ReleaseCapture();
        if (Math.Abs(y - _pressedStartY) >= DpiScale.DipToPixels(DetachDragThresholdDip, _dpi) && index < _viewModel.Items.Count)
        {
            TabDetachRequested?.Invoke(_viewModel.Items[index].Identity);
        }
    }

    private void HandleEmptyDragMove(int clientX, int clientY)
    {
        int dx = clientX - _pressedStartX;
        int dy = clientY - _pressedStartY;
        if (!_dragEventStarted && (Math.Abs(dx) >= DpiScale.DipToPixels(MoveDragThresholdDip, _dpi) || Math.Abs(dy) >= DpiScale.DipToPixels(MoveDragThresholdDip, _dpi)))
        {
            _dragEventStarted = true;
            StripDragStarted?.Invoke(_pressedStartX, _pressedStartY);
        }

        if (_dragEventStarted)
        {
            System.Drawing.Point pt = new(clientX, clientY);
            PInvoke.ClientToScreen((HWND)_hwnd, &pt);
            StripDragMoved?.Invoke(pt.X, pt.Y);
        }
    }

    private void HandleCaptureChanged()
    {
        _pressedTabIndex = -1;
        _pressedCloseIndex = -1;
        _draggingEmpty = false;
        if (_dragEventStarted)
        {
            _dragEventStarted = false;
            StripDragEnded?.Invoke();
        }
    }
}
