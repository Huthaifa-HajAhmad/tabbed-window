using System.Runtime.InteropServices;
using WindowsTabber.Core;

namespace WindowsTabber.Strip;

/// <summary>
/// Win32 structs, dark-mode/High-Contrast helpers, and P/Invokes extracted from
/// <see cref="SearchablePickerWindow"/> and <see cref="InlineTextPromptWindow"/>.
/// </summary>
internal static unsafe class SearchablePickerNative
{
    public const uint DwmwaUseImmersiveDarkMode = 20;
    public const int ColorWindow = 5;
    public const uint WmEraseBkgnd = 0x0014;
    public const uint WmCtlColorEdit = 0x0133;
    public const uint WmCtlColorListBox = 0x0134;
    public const uint WmCtlColorStatic = 0x0138;
    public const uint DarkBgColorRef = 0x00242020u;   // RGB(32, 32, 36)
    public const uint DarkTextColorRef = 0x00F6F4F4u; // RGB(244, 244, 246)

    public static bool TryHandleDarkModeColor(uint msg, nuint wParam, nint hwnd, bool useDarkMode, nint darkBrush, out nint result)
    {
        result = 0;
        if (!useDarkMode || darkBrush == 0) { return false; }
        if (msg == WmEraseBkgnd && GetClientRect(hwnd, out NativeRect rc))
        {
            _ = FillRect((nint)wParam, &rc, darkBrush);
            result = 1;
            return true;
        }
        if (msg is WmCtlColorStatic or WmCtlColorEdit or WmCtlColorListBox)
        {
            _ = SetTextColor((nint)wParam, DarkTextColorRef);
            _ = SetBkColor((nint)wParam, DarkBgColorRef);
            result = darkBrush;
            return true;
        }

        return false;
    }

    [StructLayout(LayoutKind.Sequential)] public struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct MonitorInfo { public uint Size; public NativeRect Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] public struct WndClassExW { public uint Size, Style; public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> WndProc; public int ClsExtra, WndExtra; public nint Instance, Icon, Cursor, Background; public char* MenuName, ClassName; public nint SmallIcon; }

    public static void ApplySystemChrome(nint hwnd, bool isLight, bool isHighContrast)
    {
        if (hwnd == 0) { return; }
        int dark = !isHighContrast && !isLight ? 1 : 0;
        _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, &dark, sizeof(int));
        int round = 2; // DWMWCP_ROUND
        _ = DwmSetWindowAttribute(hwnd, 33, &round, sizeof(int));
    }

    public static PixelRect GetAnchorWorkArea(PixelRect anchorRect)
    {
        NativeRect r = new() { Left = anchorRect.Left, Top = anchorRect.Top, Right = anchorRect.Right, Bottom = anchorRect.Bottom };
        nint monitor = MonitorFromRect(&r, 2); // MONITOR_DEFAULTTONEAREST
        MonitorInfo info = new() { Size = (uint)sizeof(MonitorInfo) };
        if (monitor != 0 && GetMonitorInfoW(monitor, &info))
        {
            return new PixelRect(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom);
        }

        return new PixelRect(0, 0, 1920, 1040);
    }

    [DllImport("kernel32.dll", ExactSpelling = true)] public static extern nint GetModuleHandleW(char* name);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint MonitorFromRect(NativeRect* rect, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool GetMonitorInfoW(nint monitor, MonitorInfo* info);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern ushort RegisterClassExW(WndClassExW* cls);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern nint CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool ShowWindow(nint hwnd, int cmd);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint GetForegroundWindow();
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint GetFocus();
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint SetFocus(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint DefWindowProcW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern bool SetWindowTextW(nint hwnd, string text);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern int GetWindowTextLengthW(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern int GetWindowTextW(nint hwnd, char* buf, int count);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint SendMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern nint SendMessageW(nint hwnd, uint msg, nuint wParam, string lParam);
    [DllImport("gdi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern nint CreateFontW(int h, int w, int esc, int ori, int weight, uint italic, uint under, uint strike, uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, string face);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern nint CreateSolidBrush(uint colorRef);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern uint SetTextColor(nint hdc, uint colorRef);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern uint SetBkColor(nint hdc, uint colorRef);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool GetClientRect(nint hwnd, out NativeRect rect);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern int FillRect(nint hdc, NativeRect* rect, nint brush);
    [DllImport("dwmapi.dll", ExactSpelling = true)] public static extern int DwmSetWindowAttribute(nint hwnd, uint attr, void* val, uint size);
}
