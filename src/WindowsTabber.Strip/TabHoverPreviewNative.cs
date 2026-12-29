using System.Runtime.InteropServices;

namespace WindowsTabber.Strip;

internal static unsafe partial class TabHoverPreviewNative
{
    [StructLayout(LayoutKind.Sequential)] internal struct NativeSize { public int Cx, Cy; }
    [StructLayout(LayoutKind.Sequential)] internal struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] internal struct MonitorInfo { public uint Size; public NativeRect Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] internal struct PaintStruct { public nint Hdc; public int Erase; public NativeRect Paint; public int Restore, IncUpdate; public fixed byte Rgb[32]; }
    [StructLayout(LayoutKind.Sequential)] internal struct DwmThumbnailProperties { public uint Flags; public NativeRect Destination, Source; public byte Opacity; public int Visible, SourceClientAreaOnly; }
    [StructLayout(LayoutKind.Sequential)] internal struct WndClassExW { public uint Size, Style; public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> WndProc; public int ClsExtra, WndExtra; public nint Instance, Icon, Cursor, Background; public char* MenuName, ClassName; public nint SmallIcon; }

    [DllImport("kernel32.dll", ExactSpelling = true)] internal static extern nint GetModuleHandleW(char* name);
    [DllImport("user32.dll", ExactSpelling = true)] internal static extern ushort RegisterClassExW(WndClassExW* cls);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] internal static extern nint CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll", ExactSpelling = true)] internal static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] internal static extern bool ShowWindow(nint hwnd, int cmd);
    [DllImport("user32.dll", ExactSpelling = true)] internal static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] internal static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] internal static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] internal static extern bool InvalidateRect(nint hwnd, nint rect, bool erase);
    [DllImport("user32.dll", ExactSpelling = true)] internal static extern nint BeginPaint(nint hwnd, PaintStruct* ps);
    [DllImport("user32.dll", ExactSpelling = true)] internal static extern bool EndPaint(nint hwnd, PaintStruct* ps);
    [DllImport("user32.dll", ExactSpelling = true)] internal static extern int FillRect(nint hdc, NativeRect* rect, nint brush);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] internal static extern int DrawTextW(nint hdc, string text, int count, NativeRect* rect, uint format);
    [DllImport("user32.dll", ExactSpelling = true)] internal static extern nint MonitorFromRect(NativeRect* rect, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] internal static extern bool GetMonitorInfoW(nint monitor, MonitorInfo* info);
    [DllImport("user32.dll", ExactSpelling = true)] internal static extern uint GetSysColor(int index);
    [DllImport("user32.dll", ExactSpelling = true)] internal static extern nint DefWindowProcW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("gdi32.dll", ExactSpelling = true)] internal static extern nint CreateSolidBrush(uint color);
    [DllImport("gdi32.dll", ExactSpelling = true)] internal static extern int SetBkMode(nint hdc, int mode);
    [DllImport("gdi32.dll", ExactSpelling = true)] internal static extern uint SetTextColor(nint hdc, uint color);
    [DllImport("gdi32.dll", ExactSpelling = true)] internal static extern nint SelectObject(nint hdc, nint obj);
    [DllImport("gdi32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] internal static extern nint CreateFontW(int h, int w, int esc, int ori, int weight, uint italic, uint under, uint strike, uint charset, uint outPrec, uint clipPrec, uint quality, uint pitch, string face);
    [DllImport("gdi32.dll", ExactSpelling = true)] internal static extern bool DeleteObject(nint obj);
    [DllImport("dwmapi.dll", ExactSpelling = true)] internal static extern int DwmSetWindowAttribute(nint hwnd, uint attr, void* val, uint size);
    [DllImport("dwmapi.dll", ExactSpelling = true)] internal static extern int DwmRegisterThumbnail(nint dest, nint src, out nint thumb);
    [DllImport("dwmapi.dll", ExactSpelling = true)] internal static extern int DwmUnregisterThumbnail(nint thumb);
    [DllImport("dwmapi.dll", ExactSpelling = true)] internal static extern int DwmQueryThumbnailSourceSize(nint thumb, out NativeSize size);
    [DllImport("dwmapi.dll", ExactSpelling = true)] internal static extern int DwmUpdateThumbnailProperties(nint thumb, DwmThumbnailProperties* props);
}
