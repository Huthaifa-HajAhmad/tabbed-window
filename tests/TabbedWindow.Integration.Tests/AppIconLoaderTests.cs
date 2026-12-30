using System.Runtime.InteropServices;
using TabbedWindow.Platform;
using Xunit;

namespace TabbedWindow.Integration.Tests;

public sealed unsafe class AppIconLoaderTests
{
    private const int DrawNormal = 3;

    [Theory]
    [InlineData(16)]
    [InlineData(20)]
    [InlineData(24)]
    [InlineData(32)]
    [InlineData(40)]
    public void Load_DrawsColoredLogo_WithSharpGapBetweenTabsAndWindow(int size)
    {
        uint[] pixels = Render(paused: false, size);

        (int r, _, int b) = Rgb(pixels[(size / 5 * size) + (size / 4)]);
        Assert.True(r > b + 60, $"The active tab should be orange, but red={r} and blue={b}.");

        // A blurred gap means Windows stretched an image drawn for another size.
        int gapRow = (int)Math.Round((22.0 / 64 * size) - 0.5);
        Assert.Equal(0u, pixels[(gapRow * size) + (size / 4)]);
    }

    [Fact]
    public void Load_Paused_DrawsSameShapeInGrey()
    {
        const int size = 16;
        uint[] active = Render(paused: false, size);
        uint[] paused = Render(paused: true, size);

        for (int i = 0; i < paused.Length; i++)
        {
            (int r, int g, int b) = Rgb(paused[i]);
            Assert.True(r == g && g == b, $"Pixel {i} is not grey.");
            Assert.Equal(active[i] >> 24, paused[i] >> 24);
        }
    }

    private static (int R, int G, int B) Rgb(uint argb) =>
        ((int)(argb >> 16) & 0xFF, (int)(argb >> 8) & 0xFF, (int)argb & 0xFF);

    private static uint[] Render(bool paused, int size)
    {
        nint icon = AppIconLoader.Load(paused, size);
        Assert.NotEqual(0, icon);
        BitmapInfoHeader header = new() { Size = 40, Width = size, Height = -size, Planes = 1, BitCount = 32 };
        nint dc = CreateCompatibleDC(0);
        nint bitmap = CreateDIBSection(dc, &header, 0, out uint* bits, 0, 0);
        nint previous = SelectObject(dc, bitmap);
        try
        {
            Assert.True(DrawIconEx(dc, 0, 0, icon, size, size, 0, 0, DrawNormal));
            return new ReadOnlySpan<uint>(bits, size * size).ToArray();
        }
        finally
        {
            _ = SelectObject(dc, previous);
            _ = DeleteObject(bitmap);
            _ = DeleteDC(dc);
            _ = DestroyIcon(icon);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size; public int Width, Height; public ushort Planes, BitCount;
        public uint Compression, SizeImage; public int XPels, YPels; public uint ColorsUsed, ColorsImportant;
    }

    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern nint CreateDIBSection(nint dc, BitmapInfoHeader* info, uint usage, out uint* bits, nint section, uint offset);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern bool DeleteDC(nint dc);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DrawIconEx(nint dc, int x, int y, nint icon, int w, int h, uint step, nint brush, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyIcon(nint icon);
}
