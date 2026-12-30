namespace TabbedWindow.Core;

/// <summary>Changes the size of an app icon smoothly.</summary>
public static class IconScaler
{
    /// <summary>Each target pixel becomes the average of the source pixels that it covers.</summary>
    public static void Resize(IconBitmapData icon, Span<byte> target, int size)
    {
        for (int y = 0; y < size; y++)
        {
            (int top, int bottom) = CoveredRange(y, size, icon.Height);
            for (int x = 0; x < size; x++)
            {
                (int left, int right) = CoveredRange(x, size, icon.Width);
                for (int channel = 0; channel < 4; channel++)
                {
                    target[(((y * size) + x) * 4) + channel] = Average(icon, left, top, right, bottom, channel);
                }
            }
        }
    }

    private static (int Start, int End) CoveredRange(int index, int targetSize, int sourceSize)
    {
        int start = index * sourceSize / targetSize;
        return (start, Math.Max(start + 1, (index + 1) * sourceSize / targetSize));
    }

    private static byte Average(IconBitmapData icon, int left, int top, int right, int bottom, int channel)
    {
        int sum = 0;
        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++) { sum += icon.PremultipliedBgra[(((y * icon.Width) + x) * 4) + channel]; }
        }

        return (byte)(sum / ((right - left) * (bottom - top)));
    }
}
