namespace TabbedWindow.Strip;

/// <summary>Numbers of the Windows messages that <see cref="NativeStripWindow"/> handles.</summary>
internal static class StripMessages
{
    public const uint WmMouseActivate = 0x0021, WmEraseBkgnd = 0x0014, WmSize = 0x0005, WmMouseMove = 0x0200, WmMouseLeave = 0x02A3;
    public const uint WmLButtonDown = 0x0201, WmLButtonUp = 0x0202, WmLButtonDblClk = 0x0203, WmRButtonUp = 0x0205;
    public const uint WmMButtonDown = 0x0207, WmMButtonUp = 0x0208, WmCaptureChanged = 0x0215;
    public const uint WmDpiChanged = 0x02E0, WmGetObject = 0x003D, WmSettingChange = 0x001A, WmThemeChanged = 0x031A, WmSysColorChange = 0x0015, WmAccentColorChange = 0x0320, WmDestroy = 0x0002;
    public const int MaNoActivate = 3;
}
