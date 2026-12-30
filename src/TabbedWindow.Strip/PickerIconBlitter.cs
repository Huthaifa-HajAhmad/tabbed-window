using TabbedWindow.Core;
using static TabbedWindow.Strip.SearchablePickerNative;

namespace TabbedWindow.Strip;

/// <summary>
/// Shrinks an app icon smoothly and draws it with transparency on a GDI surface.
/// </summary>
internal static unsafe class PickerIconBlitter
{
    private const uint AlphaBlend = 0x01FF0000; // Full opacity, using the transparency stored in each pixel.

    public static void Draw(nint hdc, IconBitmapData icon, int x, int y, int size)
    {
        BitmapHeader header = new() { Size = (uint)sizeof(BitmapHeader), Width = size, Height = -size, Planes = 1, BitCount = 32 };
        void* bits = null;
        nint bitmap = CreateDIBSection(hdc, &header, 0, &bits, 0, 0);
        if (bitmap == 0) { return; }
        IconScaler.Resize(icon, new Span<byte>(bits, size * size * 4), size);

        nint memory = CreateCompatibleDC(hdc);
        nint old = SelectObject(memory, bitmap);
        _ = GdiAlphaBlend(hdc, x, y, size, size, memory, 0, 0, size, size, AlphaBlend);
        _ = SelectObject(memory, old);
        _ = DeleteDC(memory);
        _ = DeleteObject(bitmap);
    }
}
