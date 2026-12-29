using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindowsTabber.Core;

namespace WindowsTabber.Platform;

/// <summary>
/// Enumerates connected monitors, work areas, and effective per-monitor DPI (dots per inch).
/// Used for diagnostics bundles and mixed-DPI verification.
/// </summary>
public static unsafe class MonitorLayoutInspector
{
    private const uint MonitorInfoPrimary = 0x00000001;
    private const int MdtEffectiveDpi = 0;

    public static IReadOnlyList<MonitorLayoutInfo> GetMonitors()
    {
        List<MonitorLayoutInfo> monitors = [];
        GCHandle handle = GCHandle.Alloc(monitors);
        try
        {
            _ = EnumDisplayMonitors(0, 0, &EnumMonitorProc, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        return monitors;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int EnumMonitorProc(nint hMonitor, nint hdc, NativeRect* rect, nint lParam)
    {
        try
        {
            List<MonitorLayoutInfo> list = (List<MonitorLayoutInfo>)GCHandle.FromIntPtr(lParam).Target!;
            MonitorInfoExW info = new() { Size = (uint)sizeof(MonitorInfoExW) };
            if (GetMonitorInfoW(hMonitor, &info))
            {
                uint dpiX = DpiScale.BaselineDpi;
                uint dpiY = DpiScale.BaselineDpi;
                if (GetDpiForMonitor(hMonitor, MdtEffectiveDpi, &dpiX, &dpiY) != 0 || dpiX == 0)
                {
                    dpiX = DpiScale.BaselineDpi;
                }

                string device = new(&info.DeviceName[0]);
                bool primary = (info.Flags & MonitorInfoPrimary) != 0;
                PixelRect bounds = new(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right, info.Monitor.Bottom);
                PixelRect work = new(info.Work.Left, info.Work.Top, info.Work.Right, info.Work.Bottom);
                list.Add(new MonitorLayoutInfo(device, primary, bounds, work, dpiX));
            }
        }
        catch { }

        return 1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoExW
    {
        public uint Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
        public fixed char DeviceName[32];
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int EnumDisplayMonitors(
        nint hdc,
        nint lprcClip,
        delegate* unmanaged[Stdcall]<nint, nint, NativeRect*, nint, int> lpfnEnum,
        nint dwData);

    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfoW(nint hMonitor, MonitorInfoExW* lpmi);

    [DllImport("shcore.dll", ExactSpelling = true)]
    private static extern int GetDpiForMonitor(nint hMonitor, int dpiType, uint* dpiX, uint* dpiY);
}
