using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using TabbedWindow.Core;
using static TabbedWindow.Strip.SearchablePickerNative;
using Color = Windows.UI.Color;

namespace TabbedWindow.Strip;

/// <summary>
/// Windows 11 rounds the top corners of a window and draws a thin line along them. Without help, the
/// desktop and that line show between the strip and the window. This small window lies in front of the
/// app window and continues the strip into both corners, with a smooth curved edge. Clicks pass through it.
/// </summary>
internal sealed unsafe class StripCornerFill : IDisposable
{
    private const string ClassName = "TabbedWindow.StripCornerFill";
    // WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE: see-through colors, and clicks go to what is behind.
    private const uint ExtendedStyle = 0x080800A0;
    private const uint KeepPlace = 0x0003, KeepOrder = 0x0004, KeepOwnerOrder = 0x0200, NoActivate = 0x0010, Show = 0x0040, Hide = 0x0080; // SWP_ flags
    private const uint PreviousInOrder = 3; // GW_HWNDPREV
    private const int CornerDip = 8; // The Windows corner radius.
    private const int BorderPx = 1; // The thin line around the window. The strip itself already covers its top row.
    private const double SmoothedBorderPx = 2; // In the corners the line also has a soft inner edge. Measured at 100% scaling.
    private const int SamplesPerSide = 4;

    private static bool s_classRegistered;
    private nint _hwnd;
    private (int Width, int Corner) _shape;
    private Color _fill, _outline;
    private bool _isWanted;

    public StripCornerFill()
    {
        EnsureClassRegistered();
        _hwnd = CreateWindowExW(ExtendedStyle, ClassName, string.Empty, 0x80000000u, 0, 0, 1, 1, 0, 0, GetModuleHandleW(null), 0); // WS_POPUP
        if (_hwnd == 0) { throw new InvalidOperationException("Failed to create the corner fill window."); }
    }

    public void SetColors(Color fill, Color outline)
    {
        if (_fill == fill && _outline == outline) { return; }
        (_fill, _outline) = (fill, outline);
        Draw();
    }

    /// <summary>
    /// Moves the strip window and places the fill directly below it. Windows moves both in one step,
    /// so they stay together and dragging costs little more than moving the strip alone.
    /// </summary>
    public void MoveWithStrip(nint stripHwnd, PixelRect strip, int stripHeightPx, uint dpi)
    {
        (int Width, int Corner) shape = (strip.Width, DpiScale.DipToPixels(CornerDip, dpi));
        int width = Math.Max(1, strip.Width), fillTop = strip.Bottom + BorderPx, fillHeight = shape.Corner - BorderPx;
        const uint flags = KeepOrder | NoActivate | KeepOwnerOrder;
        nint batch = BeginDeferWindowPos(2);
        if (batch != 0) { batch = DeferWindowPos(batch, stripHwnd, 0, strip.Left, strip.Top, width, stripHeightPx, flags); }
        if (batch != 0) { batch = DeferWindowPos(batch, _hwnd, 0, strip.Left, fillTop, width, fillHeight, flags); }
        if (batch == 0 || !EndDeferWindowPos(batch))
        {
            // Windows drops the whole batch when one step fails. The strip must follow its window in any case.
            _ = SetWindowPos(stripHwnd, 0, strip.Left, strip.Top, width, stripHeightPx, flags);
            _ = SetWindowPos(_hwnd, 0, strip.Left, fillTop, width, fillHeight, flags);
        }

        if (_shape == shape) { return; }
        _shape = shape;
        Draw();
        SetVisible(_isWanted);
    }

    /// <summary>True when the fill lies directly in front of the app window, and the strip directly in front of the fill.</summary>
    public bool IsBetween(nint stripHwnd, nint appHwnd) => GetWindow(appHwnd, PreviousInOrder) == _hwnd && GetWindow(_hwnd, PreviousInOrder) == stripHwnd;

    public void PlaceBelow(nint stripHwnd) => _ = SetWindowPos(_hwnd, stripHwnd, 0, 0, 0, 0, KeepPlace | NoActivate | KeepOwnerOrder);

    /// <summary>Shows the fill if there is something to continue. The Floating style has no strip background, and a very narrow strip has no room for two corners.</summary>
    public void SetVisible(bool visible)
    {
        _isWanted = visible;
        _ = SetWindowPos(_hwnd, 0, 0, 0, 0, 0, KeepPlace | KeepOrder | NoActivate | (visible && _fill.A > 0 && HasRoom ? Show : Hide));
    }

    public void Dispose()
    {
        if (_hwnd == 0) { return; }
        _ = DestroyWindow(_hwnd);
        _hwnd = 0;
    }

    private bool HasRoom => _shape.Width >= _shape.Corner * 2;

    private void Draw()
    {
        (int width, int corner) = _shape;
        int height = corner - BorderPx;
        if (!HasRoom || height <= 0) { return; }

        nint memory = CreateCompatibleDC(0);
        BitmapHeader header = new() { Size = (uint)sizeof(BitmapHeader), Width = width, Height = -height, Planes = 1, BitCount = 32 }; // Negative height: first row is on top.
        uint* pixels = null;
        nint bitmap = CreateDIBSection(memory, &header, 0, (void**)&pixels, 0, 0);
        if (bitmap != 0)
        {
            // Windows clears a new bitmap, so everything between the two corners is fully transparent.
            FillCorners(new Span<uint>(pixels, width * height), width, corner);
            nint previous = SelectObject(memory, bitmap);
            NativeSize size = new() { Width = width, Height = height };
            NativeSize origin = default;
            uint blend = 0x01FF0000; // AC_SRC_ALPHA with full strength: use the alpha value of each pixel.
            _ = UpdateLayeredWindow(_hwnd, 0, null, &size, memory, &origin, 0, &blend, 2); // ULW_ALPHA
            _ = SelectObject(memory, previous);
            _ = DeleteObject(bitmap);
        }

        _ = DeleteDC(memory);
    }

    private void FillCorners(Span<uint> pixels, int width, int corner)
    {
        for (int y = 0; y < corner - BorderPx; y++)
        {
            for (int x = 0; x < corner; x++)
            {
                // The outline stops where the window's own line begins. The fill covers the round part of that line.
                uint color = x < BorderPx
                    ? Premultiply(_outline, GetCoverage(x, y + BorderPx, corner, radius: corner))
                    : Premultiply(_fill, GetCoverage(x, y + BorderPx, corner, radius: corner - SmoothedBorderPx));
                pixels[(y * width) + x] = color;
                pixels[(y * width) + width - 1 - x] = color;
            }
        }
    }

    // Part of the pixel (0 to 1) that lies outside the round window, counted with 16 points. This gives a smooth edge.
    private static double GetCoverage(int x, int y, int corner, double radius)
    {
        int outside = 0;
        for (int i = 0; i < SamplesPerSide * SamplesPerSide; i++)
        {
            double dx = corner - x - (((i % SamplesPerSide) + 0.5) / SamplesPerSide);
            double dy = corner - y - (((i / SamplesPerSide) + 0.5) / SamplesPerSide);
            if ((dx * dx) + (dy * dy) > radius * radius) { outside++; }
        }

        return outside / (double)(SamplesPerSide * SamplesPerSide);
    }

    // A layered window needs colors that are already multiplied by their alpha value.
    private static uint Premultiply(Color color, double coverage)
    {
        double alpha = coverage * color.A / 255;
        return ((uint)Math.Round(alpha * 255) << 24) | ((uint)Math.Round(alpha * color.R) << 16) | ((uint)Math.Round(alpha * color.G) << 8) | (uint)Math.Round(alpha * color.B);
    }

    private static void EnsureClassRegistered()
    {
        if (s_classRegistered) { return; }
        fixed (char* name = ClassName)
        {
            WndClassExW cls = new() { Size = (uint)sizeof(WndClassExW), WndProc = &WndProc, Instance = GetModuleHandleW(null), ClassName = name };
            if (RegisterClassExW(&cls) == 0) { throw new InvalidOperationException("Failed to register the corner fill class."); }
        }

        s_classRegistered = true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam) => DefWindowProcW(hwnd, msg, wParam, lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize { public int Width, Height; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader { public uint Size; public int Width, Height; public ushort Planes, BitCount; public uint Compression, SizeImage; public int XPelsPerMeter, YPelsPerMeter; public uint ColorsUsed, ColorsImportant; }

    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool UpdateLayeredWindow(nint hwnd, nint screen, NativeSize* position, NativeSize* size, nint source, NativeSize* sourceOrigin, uint colorKey, uint* blend, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint GetWindow(nint hwnd, uint command);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint BeginDeferWindowPos(int count);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint DeferWindowPos(nint batch, nint hwnd, nint after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool EndDeferWindowPos(nint batch);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern nint CreateCompatibleDC(nint hdc);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern nint CreateDIBSection(nint hdc, BitmapHeader* info, uint usage, void** bits, nint section, uint offset);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern bool DeleteDC(nint hdc);
}
