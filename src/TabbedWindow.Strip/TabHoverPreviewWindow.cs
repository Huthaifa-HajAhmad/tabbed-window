using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TabbedWindow.Core;
using static TabbedWindow.Strip.TabHoverPreviewNative;

namespace TabbedWindow.Strip;

public sealed record TabPreviewInfo(
    nint SourceHwnd,
    string Title,
    string ProcessName,
    bool IsMinimized,
    bool IsUnresponsive,
    bool IsPinned,
    string? AccentColorHex,
    string? AutoGroupedRuleName,
    RgbColor? TitleBarColor = null);

/// <summary>
/// Non-activating hover preview popup powered by Windows DWM thumbnails (DwmRegisterThumbnail).
/// Omits WS_EX_NOREDIRECTIONBITMAP so DWM composites the live/cached window frame cleanly onto
/// the popup surface, and falls back to a crisp info card when thumbnail pixels are unavailable.
/// </summary>
public sealed unsafe class TabHoverPreviewWindow : IDisposable
{
    private const string ClassName = "TabbedWindow.HoverPreview";
    private const uint WmMouseActivate = 0x0021, WmPaint = 0x000F, WmDpiChanged = 0x02E0, WmDestroy = 0x0002;
    private const int MaNoActivate = 3, WidthDip = 264, HeaderHeightDip = 44, ThumbHeightDip = 148, FallbackBodyDip = 52;
    private const uint DwmTnpRectDestination = 0x00000001, DwmTnpOpacity = 0x00000004, DwmTnpVisible = 0x00000008, DwmTnpSourceClientAreaOnly = 0x00000010;

    private static readonly Dictionary<nint, TabHoverPreviewWindow> s_instances = [];
    private static bool s_classRegistered;

    private readonly StripTheme _theme = new() { MatchesStrip = true };
    private nint _hwnd, _thumbnail, _currentSourceHwnd;
    private uint _dpi = DpiScale.BaselineDpi;
    private int _widthPx, _heightPx;
    private TabPreviewInfo? _info;
    private bool _disposed;

    public nint Hwnd => _hwnd;
    public bool IsVisible => _hwnd != 0 && IsWindowVisible(_hwnd);
    public bool HasLiveThumbnail => _thumbnail != 0;
    public nint CurrentSourceHwnd => _currentSourceHwnd;
    public Windows.UI.Color PanelColor => _theme.PanelColor;

    public void Show(TabPreviewInfo info, PixelRect tabScreenRect, uint dpi)
    {
        if (_disposed) { return; }
        _theme.TitleBarColor = info.TitleBarColor;
        _theme.Refresh();
        _dpi = dpi == 0 ? DpiScale.BaselineDpi : dpi;
        _info = info;
        EnsureCreated();
        ApplyDwmChrome();

        bool hasThumb = TryRegisterThumbnail(info.SourceHwnd, out NativeSize srcSize);
        int bodyDip = hasThumb ? ThumbHeightDip : FallbackBodyDip;
        _widthPx = DpiScale.DipToPixels(WidthDip, _dpi);
        _heightPx = DpiScale.DipToPixels(HeaderHeightDip + bodyDip, _dpi);

        PixelRect clamped = ComputePopupRect(tabScreenRect, _widthPx, _heightPx, _dpi);
        _ = SetWindowPos(_hwnd, -1 /* HWND_TOPMOST */, clamped.Left, clamped.Top, _widthPx, _heightPx, 0x0010u);
        if (hasThumb && !UpdateThumbnailRect(srcSize))
        {
            _heightPx = DpiScale.DipToPixels(HeaderHeightDip + FallbackBodyDip, _dpi);
            clamped = ComputePopupRect(tabScreenRect, _widthPx, _heightPx, _dpi);
            _ = SetWindowPos(_hwnd, -1, clamped.Left, clamped.Top, _widthPx, _heightPx, 0x0010u);
        }

        _ = InvalidateRect(_hwnd, 0, true);
        _ = ShowWindow(_hwnd, 4); // SW_SHOWNOACTIVATE
    }

    public void ApplyVisualOptions(StripVisualOptions options) => _theme.Apply(options);

    public void Hide()
    {
        UnregisterThumbnail();
        _info = null;
        if (_hwnd != 0) { _ = ShowWindow(_hwnd, 0); }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        UnregisterThumbnail();
        if (_hwnd != 0) { s_instances.Remove(_hwnd); _ = DestroyWindow(_hwnd); _hwnd = 0; }
    }

    private void EnsureCreated()
    {
        if (_hwnd != 0) { return; }
        EnsureClassRegistered();
        // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW; intentionally omit WS_EX_NOREDIRECTIONBITMAP for DWM thumbnail output.
        _hwnd = CreateWindowExW(0x08000080u, ClassName, "Tab Preview", 0x82000000u, 0, 0, 264, 192, 0, 0, GetModuleHandleW(null), 0);
        if (_hwnd == 0) { throw new InvalidOperationException("Failed to create hover preview popup."); }
        s_instances[_hwnd] = this;
    }

    private void ApplyDwmChrome()
    {
        int round = 2; // DWMWCP_ROUND
        _ = DwmSetWindowAttribute(_hwnd, 33, &round, sizeof(int));
        int dark = _theme.IsLight ? 0 : 1;
        _ = DwmSetWindowAttribute(_hwnd, 20, &dark, sizeof(int));
        uint border = _theme.BorderColorRef;
        _ = DwmSetWindowAttribute(_hwnd, 34, &border, sizeof(uint));
    }

    private bool TryRegisterThumbnail(nint sourceHwnd, out NativeSize srcSize)
    {
        srcSize = default;
        if (_thumbnail != 0 && _currentSourceHwnd != sourceHwnd) { UnregisterThumbnail(); }
        if (sourceHwnd == 0 || !IsWindow(sourceHwnd)) { UnregisterThumbnail(); return false; }

        if (_thumbnail == 0)
        {
            if (DwmRegisterThumbnail(_hwnd, sourceHwnd, out nint handle) != 0 || handle == 0) { return false; }
            _thumbnail = handle;
            _currentSourceHwnd = sourceHwnd;
        }

        if (DwmQueryThumbnailSourceSize(_thumbnail, out srcSize) != 0 || srcSize.Cx <= 0 || srcSize.Cy <= 0)
        {
            UnregisterThumbnail();
            return false;
        }

        return true;
    }

    private bool UpdateThumbnailRect(NativeSize srcSize)
    {
        if (_thumbnail == 0) { return false; }
        int pad = DpiScale.DipToPixels(8, _dpi);
        int top = DpiScale.DipToPixels(HeaderHeightDip, _dpi);
        int availW = Math.Max(1, _widthPx - (pad * 2));
        int availH = Math.Max(1, _heightPx - top - pad);
        double scale = Math.Min(availW / (double)srcSize.Cx, availH / (double)srcSize.Cy);
        int dstW = Math.Max(1, (int)Math.Round(srcSize.Cx * scale));
        int dstH = Math.Max(1, (int)Math.Round(srcSize.Cy * scale));
        int dstLeft = pad + ((availW - dstW) / 2);
        int dstTop = top + ((availH - dstH) / 2);

        DwmThumbnailProperties props = new()
        {
            Flags = DwmTnpVisible | DwmTnpRectDestination | DwmTnpOpacity | DwmTnpSourceClientAreaOnly,
            Destination = new NativeRect { Left = dstLeft, Top = dstTop, Right = dstLeft + dstW, Bottom = dstTop + dstH },
            Opacity = 255,
            Visible = 1,
            SourceClientAreaOnly = 0
        };
        if (DwmUpdateThumbnailProperties(_thumbnail, &props) != 0)
        {
            UnregisterThumbnail();
            return false;
        }

        return true;
    }

    private void UnregisterThumbnail()
    {
        if (_thumbnail != 0) { _ = DwmUnregisterThumbnail(_thumbnail); _thumbnail = 0; }
        _currentSourceHwnd = 0;
    }

    private static PixelRect ComputePopupRect(PixelRect tabRect, int w, int h, uint dpi)
    {
        NativeRect anchor = new() { Left = tabRect.Left, Top = tabRect.Top, Right = tabRect.Right, Bottom = tabRect.Bottom };
        nint monitor = MonitorFromRect(&anchor, 2);
        MonitorInfo mi = new() { Size = (uint)sizeof(MonitorInfo) };
        PixelRect work = monitor != 0 && GetMonitorInfoW(monitor, &mi)
            ? new PixelRect(mi.Work.Left, mi.Work.Top, mi.Work.Right, mi.Work.Bottom)
            : new PixelRect(0, 0, 1920, 1040);

        int gap = DpiScale.DipToPixels(6, dpi);
        int x = Math.Clamp(tabRect.Left, work.Left, Math.Max(work.Left, work.Right - w));
        int belowY = tabRect.Bottom + gap;
        int y = belowY + h <= work.Bottom ? belowY : Math.Max(work.Top, tabRect.Top - gap - h);
        return new PixelRect(x, y, x + w, y + h);
    }

    private void Paint(nint hwnd)
    {
        PaintStruct ps;
        nint hdc = BeginPaint(hwnd, &ps);
        if (hdc == 0) { return; }
        try
        {
            Windows.UI.Color bg = _theme.PanelColor;
            nint bgBrush = CreateSolidBrush(StripTheme.ToColorRef(bg));
            NativeRect full = new() { Left = 0, Top = 0, Right = _widthPx, Bottom = _heightPx };
            _ = FillRect(hdc, &full, bgBrush);
            _ = DeleteObject(bgBrush);
            if (_info is null) { return; }

            Windows.UI.Color accent = _theme.ParseAccentOrDefault(_info.AccentColorHex);
            nint accentBrush = CreateSolidBrush(StripTheme.ToColorRef(accent));
            NativeRect bar = new() { Left = 0, Top = 0, Right = _widthPx, Bottom = Math.Max(2, DpiScale.DipToPixels(3, _dpi)) };
            _ = FillRect(hdc, &bar, accentBrush);
            _ = DeleteObject(accentBrush);
            PaintLabels(hdc, _info);
        }
        finally { _ = EndPaint(hwnd, &ps); }
    }

    private void PaintLabels(nint hdc, TabPreviewInfo info)
    {
        _ = SetBkMode(hdc, 1);
        nint titleFont = CreateFontW(-DpiScale.DipToPixels(12, _dpi), 0, 0, 0, 600, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI Variable Text");
        nint subFont = CreateFontW(-DpiScale.DipToPixels(11, _dpi), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI Variable Text");
        nint oldFont = SelectObject(hdc, titleFont);
        try
        {
            int pad = DpiScale.DipToPixels(10, _dpi);
            _ = SetTextColor(hdc, StripTheme.ToColorRef(_theme.PanelText));
            NativeRect tr = new() { Left = pad, Top = DpiScale.DipToPixels(8, _dpi), Right = _widthPx - pad, Bottom = DpiScale.DipToPixels(26, _dpi) };
            string title = string.IsNullOrWhiteSpace(info.Title) ? "Window" : info.Title;
            _ = DrawTextW(hdc, title, title.Length, &tr, 0x8820u); // DT_SINGLELINE | DT_END_ELLIPSIS | DT_NOPREFIX

            _ = SelectObject(hdc, subFont);
            _ = SetTextColor(hdc, StripTheme.ToColorRef(_theme.PanelHintText));
            NativeRect sr = new() { Left = pad, Top = DpiScale.DipToPixels(25, _dpi), Right = _widthPx - pad, Bottom = DpiScale.DipToPixels(42, _dpi) };
            string subtitle = BuildSubtitle(info);
            _ = DrawTextW(hdc, subtitle, subtitle.Length, &sr, 0x8820u);

            if (_thumbnail == 0)
            {
                NativeRect fr = new() { Left = pad, Top = DpiScale.DipToPixels(HeaderHeightDip + 8, _dpi), Right = _widthPx - pad, Bottom = _heightPx - pad };
                string msg = info.IsMinimized ? "Minimized — click to restore and view" : "Preview unavailable";
                _ = DrawTextW(hdc, msg, msg.Length, &fr, 0x8820u);
            }
        }
        finally
        {
            _ = SelectObject(hdc, oldFont);
            if (titleFont != 0) { _ = DeleteObject(titleFont); }
            if (subFont != 0) { _ = DeleteObject(subFont); }
        }
    }

    private static string BuildSubtitle(TabPreviewInfo info)
    {
        List<string> parts = [];
        if (!string.IsNullOrWhiteSpace(info.ProcessName)) { parts.Add(info.ProcessName); }
        if (info.IsUnresponsive) { parts.Add("Not responding"); }
        else if (info.IsMinimized) { parts.Add("Minimized"); }
        if (info.IsPinned) { parts.Add("Pinned"); }
        if (!string.IsNullOrWhiteSpace(info.AutoGroupedRuleName)) { parts.Add($"Rule: {info.AutoGroupedRuleName}"); }
        return string.Join(" · ", parts);
    }

    private static void EnsureClassRegistered()
    {
        if (s_classRegistered) { return; }
        fixed (char* name = ClassName)
        {
            WndClassExW cls = new() { Size = (uint)sizeof(WndClassExW), WndProc = &WndProc, Instance = GetModuleHandleW(null), ClassName = name };
            if (RegisterClassExW(&cls) == 0) { throw new InvalidOperationException("Failed to register hover preview class."); }
        }
        s_classRegistered = true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        try
        {
            if (!s_instances.TryGetValue(hwnd, out TabHoverPreviewWindow? self)) { return DefWindowProcW(hwnd, msg, wParam, lParam); }
            if (msg == WmMouseActivate) { return MaNoActivate; }
            if (msg == WmPaint) { self.Paint(hwnd); return 0; }
            if (msg == WmDpiChanged && self._info is not null)
            {
                self._dpi = (uint)(wParam & 0xFFFF);
                int bodyDip = self._thumbnail != 0 ? ThumbHeightDip : FallbackBodyDip;
                self._widthPx = DpiScale.DipToPixels(WidthDip, self._dpi);
                self._heightPx = DpiScale.DipToPixels(HeaderHeightDip + bodyDip, self._dpi);
                _ = SetWindowPos(hwnd, -1, 0, 0, self._widthPx, self._heightPx, 0x0012u); // SWP_NOMOVE | SWP_NOACTIVATE
                if (self._thumbnail != 0 && DwmQueryThumbnailSourceSize(self._thumbnail, out NativeSize sz) == 0) { _ = self.UpdateThumbnailRect(sz); }
                _ = InvalidateRect(hwnd, 0, true);
                return 0;
            }
            if (msg == WmDestroy) { self.UnregisterThumbnail(); s_instances.Remove(hwnd); return 0; }
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
        catch { return DefWindowProcW(hwnd, msg, wParam, lParam); }
    }
}
