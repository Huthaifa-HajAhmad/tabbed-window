using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TabbedWindow.Core;

namespace TabbedWindow.Strip;

/// <summary>
/// Lightweight temporary activating popup with a native EDIT control for inline tab rename
/// and naming saved workspaces. Keeps the main tab strip non-activating and adds zero idle RAM.
/// </summary>
public sealed unsafe class InlineTextPromptWindow : IDisposable
{
    private const string ClassName = "TabbedWindow.InlinePrompt";
    private const uint WmActivate = 0x0006, WmKeyDown = 0x0100, WmDestroy = 0x0002, WmSetFont = 0x0030;
    private const int WaInactive = 0, VkEscape = 0x1B, VkReturn = 0x0D;
    private const int WidthDip = 340, PadDip = 14, LabelHDip = 20, EditHDip = 22;

    private static readonly Dictionary<nint, InlineTextPromptWindow> s_instances = [];
    private static bool s_classRegistered;

    private readonly PopupColors _colors = new();
    private nint _hwnd, _labelHwnd, _editHwnd, _font, _priorFg;
    private uint _cachedDpi;
    private Action<string>? _onCommit;
    private Func<nint, bool>? _canRestoreFg;
    private bool _closing, _disposed;

    public bool IsOpen => _hwnd != 0 && IsWindowVisible(_hwnd);

    public void ApplyVisualOptions(StripVisualOptions options) => _colors.SetOptions(options);

    public void Show(
        PixelRect anchorRect,
        uint dpi,
        string caption,
        string initialText,
        nint priorForeground,
        Func<nint, bool> canRestoreForeground,
        Action<string> onCommit)
    {
        if (_disposed) { return; }
        Hide(restoreFocus: false);
        uint safeDpi = dpi == 0 ? DpiScale.BaselineDpi : dpi;
        EnsureCreated(safeDpi);

        _onCommit = onCommit;
        _priorFg = priorForeground;
        _canRestoreFg = canRestoreForeground;
        _colors.ApplyTo(_hwnd);

        int w = DpiScale.DipToPixels(WidthDip, safeDpi);
        int pad = DpiScale.DipToPixels(PadDip, safeDpi);
        int lblH = DpiScale.DipToPixels(LabelHDip, safeDpi);
        int editH = DpiScale.DipToPixels(EditHDip, safeDpi);
        int totalH = (pad * 3) + lblH + editH;

        PixelRect work = GetWorkArea(anchorRect);
        int gap = DpiScale.DipToPixels(4, safeDpi);
        int x = Math.Clamp(anchorRect.Left, work.Left, Math.Max(work.Left, work.Right - w));
        int belowY = anchorRect.Bottom + gap;
        int y = belowY + totalH <= work.Bottom ? belowY : Math.Max(work.Top, anchorRect.Top - gap - totalH);

        _ = SetWindowPos(_hwnd, 0, x, y, w, totalH, 0x0004u);
        _ = SetWindowPos(_labelHwnd, 0, pad, pad, w - (pad * 2), lblH, 0x0004u);
        _ = SetWindowPos(_editHwnd, 0, pad, (pad * 2) + lblH, w - (pad * 2), editH, 0x0004u);

        _ = SetWindowTextW(_labelHwnd, caption);
        _ = SetWindowTextW(_editHwnd, initialText);
        _ = ShowWindow(_hwnd, 5); // SW_SHOW
        _ = SetForegroundWindow(_hwnd);
        _ = SetFocus(_editHwnd);
        _ = SendMessageW(_editHwnd, 0x00B1, 0, -1); // EM_SETSEL select all
    }

    public bool PreTranslateKey(uint message, nuint wParam)
    {
        if (!IsOpen || message != WmKeyDown) { return false; }
        if ((int)wParam == VkEscape) { Hide(restoreFocus: true); return true; }
        if ((int)wParam == VkReturn)
        {
            string value = ReadEditText();
            Action<string>? commit = _onCommit;
            Hide(restoreFocus: true);
            commit?.Invoke(value);
            return true;
        }

        return false;
    }

    public void Hide(bool restoreFocus)
    {
        if (_closing || _hwnd == 0) { return; }
        _closing = true;
        try
        {
            bool ownsFocus = GetForegroundWindow() is nint fg && (fg == _hwnd || fg == _editHwnd || fg == _labelHwnd);
            _ = ShowWindow(_hwnd, 0);
            if (restoreFocus && ownsFocus && _priorFg != 0 && (_canRestoreFg?.Invoke(_priorFg) ?? false))
            {
                _ = SetForegroundWindow(_priorFg);
            }

            _priorFg = 0;
            _onCommit = null;
        }
        finally { _closing = false; }
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        Hide(restoreFocus: false);
        if (_hwnd != 0) { s_instances.Remove(_hwnd); _ = DestroyWindow(_hwnd); _hwnd = 0; }
        if (_font != 0) { _ = DeleteObject(_font); _font = 0; }
        _colors.Dispose();
    }

    private void EnsureCreated(uint dpi)
    {
        if (_hwnd == 0)
        {
            EnsureClassRegistered();
            nint inst = GetModuleHandleW(null);
            _hwnd = CreateWindowExW(0x00000080u, ClassName, "Tabbed Window", 0x82000000u, 0, 0, 320, 80, 0, 0, inst, 0);
            if (_hwnd == 0) { throw new InvalidOperationException("Failed to create inline prompt window."); }
            s_instances[_hwnd] = this;
            _labelHwnd = CreateWindowExW(0, "STATIC", string.Empty, 0x50000000u, 10, 10, 300, 20, _hwnd, 0, inst, 0);
            _editHwnd = CreateWindowExW(0, "EDIT", string.Empty, 0x50010080u, 10, 36, 300, 30, _hwnd, 0, inst, 0);
        }

        if (_cachedDpi != dpi)
        {
            if (_font != 0) { _ = DeleteObject(_font); _font = 0; }
            _font = CreateFontW(-DpiScale.DipToPixels(13, dpi), 0, 0, 0, 400, 0, 0, 0, 1, 0, 0, 5, 0, "Segoe UI Variable Text");
            if (_font != 0)
            {
                _ = SendMessageW(_labelHwnd, WmSetFont, (nuint)_font, 1);
                _ = SendMessageW(_editHwnd, WmSetFont, (nuint)_font, 1);
            }
            _cachedDpi = dpi;
        }
    }

    /// <summary>Draws an accent line under the text box, because the box itself has no border.</summary>
    private void PaintInputLine(nint hdc)
    {
        int pad = DpiScale.DipToPixels(PadDip, _cachedDpi);
        int top = (pad * 2) + DpiScale.DipToPixels(LabelHDip + EditHDip + 2, _cachedDpi);
        int width = DpiScale.DipToPixels(WidthDip, _cachedDpi);
        PopupColors.Fill(hdc, pad, top, width - pad, top + Math.Max(1, DpiScale.DipToPixels(2, _cachedDpi)), _colors.Theme.AccentBorder);
    }

    private string ReadEditText()
    {
        int len = GetWindowTextLengthW(_editHwnd);
        if (len <= 0) { return string.Empty; }
        char[] buf = new char[len + 1];
        fixed (char* p = buf)
        {
            int copied = GetWindowTextW(_editHwnd, p, buf.Length);
            return copied > 0 ? new string(p, 0, copied) : string.Empty;
        }
    }

    private static PixelRect GetWorkArea(PixelRect r)
    {
        NativeRect nr = new() { Left = r.Left, Top = r.Top, Right = r.Right, Bottom = r.Bottom };
        nint monitor = MonitorFromRect(&nr, 2);
        MonitorInfo mi = new() { Size = (uint)sizeof(MonitorInfo) };
        return monitor != 0 && GetMonitorInfoW(monitor, &mi)
            ? new PixelRect(mi.Work.Left, mi.Work.Top, mi.Work.Right, mi.Work.Bottom)
            : new PixelRect(0, 0, 1920, 1040);
    }

    private static void EnsureClassRegistered()
    {
        if (s_classRegistered) { return; }
        fixed (char* name = ClassName)
        {
            WndClassExW cls = new() { Size = (uint)sizeof(WndClassExW), WndProc = &WndProc, Instance = GetModuleHandleW(null), Background = 6, ClassName = name };
            if (RegisterClassExW(&cls) == 0) { throw new InvalidOperationException("Failed to register inline prompt class."); }
        }
        s_classRegistered = true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        try
        {
            if (!s_instances.TryGetValue(hwnd, out InlineTextPromptWindow? self)) { return DefWindowProcW(hwnd, msg, wParam, lParam); }
            if (self._colors.TryHandleMessage(hwnd, msg, wParam, out nint colorResult))
            {
                if (msg == PopupColors.WmEraseBackground) { self.PaintInputLine((nint)wParam); }
                return colorResult;
            }
            if (msg == WmActivate && (int)(wParam & 0xFFFF) == WaInactive && !self._closing) { self.Hide(restoreFocus: false); return 0; }
            if (msg == WmDestroy) { s_instances.Remove(hwnd); return 0; }
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
        catch { return DefWindowProcW(hwnd, msg, wParam, lParam); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public uint Size; public NativeRect Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct WndClassExW { public uint Size, Style; public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> WndProc; public int ClsExtra, WndExtra; public nint Instance, Icon, Cursor, Background; public char* MenuName, ClassName; public nint SmallIcon; }
    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern nint GetModuleHandleW(char* name);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern ushort RegisterClassExW(WndClassExW* cls);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool ShowWindow(nint hwnd, int cmd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SetFocus(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint MonitorFromRect(NativeRect* rect, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetMonitorInfoW(nint monitor, MonitorInfo* info);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint DefWindowProcW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern bool SetWindowTextW(nint hwnd, string text);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetWindowTextLengthW(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetWindowTextW(nint hwnd, char* buf, int count);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint SendMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("gdi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern nint CreateFontW(int h, int w, int esc, int ori, int weight, uint italic, uint under, uint strike, uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, string face);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern bool DeleteObject(nint obj);
}
