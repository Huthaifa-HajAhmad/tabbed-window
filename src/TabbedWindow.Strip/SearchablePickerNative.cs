using System.Runtime.InteropServices;
using TabbedWindow.Core;

namespace TabbedWindow.Strip;

/// <summary>
/// Win32 structs and functions shared by <see cref="SearchablePickerWindow"/>,
/// <see cref="InlineTextPromptWindow"/> and their painters.
/// </summary>
internal static unsafe class SearchablePickerNative
{
    [StructLayout(LayoutKind.Sequential)] public struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct MonitorInfo { public uint Size; public NativeRect Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] public struct WndClassExW { public uint Size, Style; public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> WndProc; public int ClsExtra, WndExtra; public nint Instance, Icon, Cursor, Background; public char* MenuName, ClassName; public nint SmallIcon; }
    [StructLayout(LayoutKind.Sequential)] public struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct MeasureItem { public uint ControlType, ControlId, ItemId, ItemWidth, ItemHeight; public nuint ItemData; }
    [StructLayout(LayoutKind.Sequential)] public struct DrawItem { public uint ControlType, ControlId, ItemId, Action, State; public nint Hwnd, Hdc; public NativeRect Rect; public nuint ItemData; }
    [StructLayout(LayoutKind.Sequential)] public struct BitmapHeader { public uint Size; public int Width, Height; public ushort Planes, BitCount; public uint Compression, SizeImage; public int XPelsPerMeter, YPelsPerMeter; public uint ColorsUsed, ColorsImportant; }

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
    [DllImport("user32.dll", ExactSpelling = true)] public static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("dwmapi.dll", ExactSpelling = true)] public static extern int DwmSetWindowAttribute(nint hwnd, uint attr, void* val, uint size);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool InvalidateRect(nint hwnd, NativeRect* rect, bool erase);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint LoadCursorW(nint instance, nint cursorId);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint SetWindowLongPtrW(nint hwnd, int index, nint value);
    [DllImport("user32.dll", ExactSpelling = true)] public static extern nint CallWindowProcW(nint previous, nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] public static extern int DrawTextW(nint hdc, string text, int count, NativeRect* rect, uint format);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern int SetBkMode(nint hdc, int mode);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern nint SelectObject(nint hdc, nint obj);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern nint GetStockObject(int index);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern bool RoundRect(nint hdc, int left, int top, int right, int bottom, int width, int height);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern nint CreateCompatibleDC(nint hdc);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern bool DeleteDC(nint hdc);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern nint CreateDIBSection(nint hdc, BitmapHeader* info, uint usage, void** bits, nint section, uint offset);
    [DllImport("gdi32.dll", ExactSpelling = true)] public static extern bool GdiAlphaBlend(nint dest, int x, int y, int w, int h, nint src, int sx, int sy, int sw, int sh, uint blend);
}
