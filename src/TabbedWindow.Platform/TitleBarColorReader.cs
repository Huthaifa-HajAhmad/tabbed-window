using System.Runtime.InteropServices;
using TabbedWindow.Core;
using Windows.Win32;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TabbedWindow.Platform;

/// <summary>
/// Reads the title bar color of a window from the screen, because Windows has no function that returns it.
/// It looks at one row of pixels in memory and stores nothing.
/// </summary>
public static unsafe class TitleBarColorReader
{
    private const int SampleWidth = 128, BelowTopEdgeDip = 4;
    private const uint CopySource = 0x00CC0020; // SRCCOPY

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader { public uint Size; public int Width, Height; public ushort Planes, BitCount; public uint Compression, SizeImage; public int XPelsPerMeter, YPelsPerMeter; public uint ColorsUsed, ColorsImportant; }

    /// <summary>Returns null when the window is too narrow or when another window covers the place to read.</summary>
    public static RgbColor? TryRead(nint hwnd, PixelRect window, uint dpi)
    {
        // The middle of the title bar normally has no icon, title or buttons.
        int x = window.Left + ((window.Width - SampleWidth) / 2), y = window.Top + DpiScale.DipToPixels(BelowTopEdgeDip, dpi);
        if (window.Width < SampleWidth * 2 || !IsOnTop(hwnd, x, y) || !IsOnTop(hwnd, x + SampleWidth - 1, y)) { return null; }

        nint screen = GetDC(0), memory = CreateCompatibleDC(screen);
        BitmapHeader header = new() { Size = (uint)sizeof(BitmapHeader), Width = SampleWidth, Height = 1, Planes = 1, BitCount = 32 };
        uint* pixels = null;
        nint bitmap = CreateDIBSection(memory, &header, 0, (void**)&pixels, 0, 0);
        nint previous = SelectObject(memory, bitmap);
        bool copied = bitmap != 0 && BitBlt(memory, 0, 0, SampleWidth, 1, screen, x, y, CopySource);
        RgbColor? color = copied ? FindMostCommon(new ReadOnlySpan<uint>(pixels, SampleWidth)) : null;

        _ = SelectObject(memory, previous);
        _ = DeleteObject(bitmap);
        _ = DeleteDC(memory);
        _ = ReleaseDC(0, screen);
        return color;
    }

    public static RgbColor FindMostCommon(ReadOnlySpan<uint> pixels)
    {
        uint common = 0;
        int highest = 0;
        foreach (uint candidate in pixels)
        {
            int count = 0;
            foreach (uint pixel in pixels) { if (((pixel ^ candidate) & 0xFFFFFF) == 0) { count++; } }
            if (count > highest) { (common, highest) = (candidate, count); }
        }

        return new RgbColor((byte)(common >> 16), (byte)(common >> 8), (byte)common);
    }

    private static bool IsOnTop(nint hwnd, int x, int y) => (nint)PInvoke.GetAncestor(PInvoke.WindowFromPoint(new(x, y)), GET_ANCESTOR_FLAGS.GA_ROOT).Value == hwnd;

    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetDC(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int ReleaseDC(nint hwnd, nint hdc);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern nint CreateCompatibleDC(nint hdc);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern nint CreateDIBSection(nint hdc, BitmapHeader* info, uint usage, void** bits, nint section, uint offset);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern nint SelectObject(nint hdc, nint obj);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern bool BitBlt(nint dest, int x, int y, int width, int height, nint source, int sourceX, int sourceY, uint operation);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern bool DeleteDC(nint hdc);
}
