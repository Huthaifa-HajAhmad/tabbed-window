using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;
using TabbedWindow.Core;
using static TabbedWindow.Strip.StripMessages;

namespace TabbedWindow.Strip;

/// <summary>
/// Plain Win32 non-activating popup window hosting a Windows.UI.Composition tab strip.
/// Supports horizontal reorder, vertical tear-off, middle-click close, overflow picker button,
/// inline notices, and live High Contrast / reduced-motion theme refreshes.
/// </summary>
public sealed unsafe partial class NativeStripWindow : ITabStrip
{
    private const int WindowBorderPx = 1;
    private static readonly Dictionary<nint, NativeStripWindow> s_instances = [];
    private readonly DispatcherQueueHost _host;
    private readonly CompositionStripRenderer _renderer;
    private readonly StripAutomationHost _automation;
    private readonly StripInteractionState _drag = new();
    private readonly StripCornerFill _cornerFill;
    private readonly nint _hwnd;
    private PixelRect _bounds;
    private TabStripViewModel _viewModel = new(Guid.Empty, [], false);
    private uint _dpi = DpiScale.BaselineDpi;
    private int _widthPx, _heightPx;
    private StripVisualOptions _visualOptions = StripVisualOptions.Default;
    private bool _trackingLeave, _isVisible, _disposed;

    public nint Hwnd => _hwnd;
    private bool HasGap => _visualOptions.StripGapDips > 0;
    public BackdropTier ActiveBackdropTier => _renderer.ActiveBackdropTier;
    public BackdropResult LastBackdropResult { get; private set; } = new(BackdropTier.SolidThemed, 0, false, string.Empty);
    public OverflowLayoutResult CurrentOverflow => _renderer.CurrentOverflow;

    public event Action<WindowIdentity>? TabSelected;
    public event Action<WindowIdentity>? TabCloseRequested;
    public event Action<WindowIdentity>? TabDetachRequested;
    public event Action<WindowIdentity, int, int>? TabTearOffRequested;
    public event Action<WindowIdentity, int, int>? TabDraggedOutside;
    public event Action? TabDragOutsideEnded;
    public Func<WindowIdentity, int, int, bool>? TabDropHandler { get; set; }
    public event Action<WindowIdentity, int>? TabReorderRequested;
    public event Action<WindowIdentity, TabContextAction, string?>? TabContextActionRequested;
    public event Action<GroupAction, PixelRect>? GroupActionRequested;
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
            _cornerFill = new StripCornerFill();
            _renderer = new CompositionStripRenderer(_host, _hwnd);
            _automation = new StripAutomationHost(_hwnd, new StripAutomationCallbacks(
                i => StripWindowInterop.ToScreenRect(_hwnd, _renderer.GetTabRectPixels(i)),
                i => StripWindowInterop.ToScreenRect(_hwnd, _renderer.GetCloseRectPixels(i)),
                GetOverflowButtonScreenRect,
                GetAddButtonScreenRect,
                () => _renderer.CurrentOverflow.ShowOverflowButton ? _renderer.CurrentOverflow.HiddenCount : 0,
                id => TabSelected?.Invoke(id),
                id => TabCloseRequested?.Invoke(id),
                action => RequestGroupAction(action)));
            s_instances[_hwnd] = this;
            SetBounds(initialBounds, _dpi);
            ApplyVisualOptions(_visualOptions);
        }
        catch { Dispose(); throw; }
    }

    public void UpdateState(TabStripViewModel viewModel)
    {
        LetGoOfMovedTab(viewModel);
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
        _bounds = bounds;
        _widthPx = Math.Max(1, bounds.Width);
        // Windows draws a thin line around the app window. A strip without a gap covers its top part, so tab and window join.
        _heightPx = Math.Max(1, bounds.Height + (HasGap ? 0 : WindowBorderPx));
        _cornerFill.MoveWithStrip(_hwnd, bounds, _heightPx, _dpi);
        _renderer.Resize(_widthPx, _heightPx, _dpi);
    }

    public void SetZOrderAbove(nint anchorHwnd)
    {
        if (_cornerFill.IsBetween(_hwnd, anchorHwnd)) { return; }
        if (StripWindowInterop.SetZOrderAbove(_hwnd, anchorHwnd)) { _cornerFill.PlaceBelow(_hwnd); }
    }

    public void SetVisible(bool visible)
    {
        _isVisible = visible;
        _cornerFill.SetVisible(visible && !HasGap);
        PInvoke.SetWindowPos((HWND)_hwnd, HWND.Null, 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER | (visible ? SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW : SET_WINDOW_POS_FLAGS.SWP_HIDEWINDOW));
    }

    public void SetBackdropTier(BackdropTier tier) => ApplyVisualOptions(_visualOptions with { BackdropTier = tier });
    public void ApplyVisualOptions(StripVisualOptions options)
    {
        bool gapChanged = HasGap != options.StripGapDips > 0;
        _visualOptions = options;
        LastBackdropResult = _renderer.ApplyVisualOptions(_hwnd, options);
        _cornerFill.SetColors(_renderer.BackdropTint, _renderer.OutlineColor);
        if (gapChanged) { SetBounds(_bounds, _dpi); }
        _cornerFill.SetVisible(_isVisible && !HasGap);
    }

    public RgbColor? TitleBarColor => _renderer.TitleBarColor;

    public void SetTitleBarColor(RgbColor? color)
    {
        if (_renderer.TitleBarColor == color) { return; }
        _renderer.TitleBarColor = color;
        if (_visualOptions.Look.FollowsTitleBar) { ApplyVisualOptions(_visualOptions); }
    }

    public void ShowNotice(string message, int durationMs = 2000) { _renderer.ShowNotice(message, durationMs); _automation.RaiseNotice(message); }
    public void ClearExpiredNotice() => _renderer.ClearExpiredNotice();
    public void SetIconBitmap(string iconKey, IconBitmapData? bitmap) => _renderer.SetIconBitmap(iconKey, bitmap);
    public PixelRect GetOverflowButtonScreenRect() => StripWindowInterop.ToScreenRect(_hwnd, _renderer.GetOverflowButtonRectPixels());
    public PixelRect GetAddButtonScreenRect() => StripWindowInterop.ToScreenRect(_hwnd, _renderer.GetAddButtonRectPixels());
    public PixelRect GetDropSlotScreenRect(int insertIndex) => StripWindowInterop.ToScreenRect(_hwnd, _renderer.GetDropSlotRectPixels(insertIndex));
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
        _cornerFill?.Dispose();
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
            case WmSettingChange or WmThemeChanged or WmSysColorChange or WmAccentColorChange:
                ApplyVisualOptions(_visualOptions);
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
                if (!_disposed) { _disposed = true; s_instances.Remove(_hwnd); _automation?.Disconnect(); _renderer?.Dispose(); _cornerFill?.Dispose(); }
                return default;
            default: return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
        }
    }
}
