using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace TabbedWindow.Platform;

/// <summary>
/// Loads the app logo from the .ico files stored inside this assembly. An .ico file holds the same
/// picture at several sizes, so small icons stay sharp instead of being scaled down.
/// </summary>
public static unsafe class AppIconLoader
{
    private const int HeaderLength = 6, EntryLength = 16;
    private const uint IconFormatVersion = 0x00030000;
    private const int SmallIconWidthMetric = 49;

    /// <summary>Width in pixels that Windows uses for tray and title bar icons at the current scaling.</summary>
    public static int SmallIconSize => GetSystemMetrics(SmallIconWidthMetric);

    /// <summary>Returns an icon handle. The caller owns it and must release it with DestroyIcon.</summary>
    public static nint Load(bool paused, int size)
    {
        string name = paused ? "icon-paused.ico" : "icon.ico";
        using Stream stream = typeof(AppIconLoader).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The app icon '{name}' is missing from the build.");
        byte[] file = new byte[stream.Length];
        stream.ReadExactly(file);

        ReadOnlySpan<byte> image = SelectImage(file, size);
        fixed (byte* bits = image)
        {
            return CreateIconFromResourceEx(bits, (uint)image.Length, 1, IconFormatVersion, size, size, 0);
        }
    }

    // Images are stored from smallest to largest, so the first one that is big enough is the best match.
    private static ReadOnlySpan<byte> SelectImage(ReadOnlySpan<byte> file, int size)
    {
        int count = BinaryPrimitives.ReadUInt16LittleEndian(file[4..]);
        ReadOnlySpan<byte> entry = default;
        for (int i = 0; i < count; i++)
        {
            entry = file.Slice(HeaderLength + (i * EntryLength), EntryLength);
            // The format stores a width of 256 as 0.
            int width = entry[0] == 0 ? 256 : entry[0];
            if (width >= size) { break; }
        }

        int length = BinaryPrimitives.ReadInt32LittleEndian(entry[8..]);
        int offset = BinaryPrimitives.ReadInt32LittleEndian(entry[12..]);
        return file.Slice(offset, length);
    }

    [DllImport("user32.dll", ExactSpelling = true)] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint CreateIconFromResourceEx(byte* bits, uint length, int isIcon, uint version, int width, int height, uint flags);
}
