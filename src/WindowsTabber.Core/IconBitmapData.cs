namespace WindowsTabber.Core;

/// <summary>
/// Owned 32-bit premultiplied BGRA pixel buffer for a decoded application icon.
/// Stored in Core so Platform extracts it off-thread and Strip uploads it to Direct2D.
/// </summary>
public sealed record IconBitmapData(int Width, int Height, byte[] PremultipliedBgra);
