namespace WindowsTabber.Core;

/// <summary>
/// Uniquely identifies a native window even after a restart.
/// Windows reuses window handles (HWND) over time, so we pair the handle
/// with the process ID (PID) and the process start time in UTC ticks.
/// </summary>
public readonly record struct WindowIdentity(nint Hwnd, uint Pid, long ProcessStartTicksUtc)
{
    public bool IsValid => Hwnd != 0 && Pid != 0 && ProcessStartTicksUtc > 0;
}
