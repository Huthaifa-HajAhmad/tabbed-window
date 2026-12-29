using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace WindowsTabber.Platform;

public sealed record TrayMenuSnapshot(
    int GroupCount,
    bool IsPaused,
    IReadOnlyList<string> Warnings);

public enum TrayCommand
{
    CommandPalette = 1,
    GroupWith = 2,
    SaveWorkspace = 3,
    TogglePause = 4,
    UngroupAll = 5,
    OpenSettings = 6,
    OpenSettingsJson = 7,
    ReloadSettings = 8,
    ExportDiagnostics = 9,
    Exit = 10
}

/// <summary>
/// Hidden ordinary top-level window hosting the system tray icon (NOTIFYICON_VERSION_4, the modern
/// Windows tray callback format) and global WM_HOTKEY callbacks. Uses an ordinary top-level window
/// instead of HWND_MESSAGE (a message-only window) so Windows still delivers the TaskbarCreated
/// broadcast sent whenever File Explorer restarts.
/// </summary>
public sealed unsafe class SystemTrayHost : IDisposable
{
    private const string ClassName = "WindowsTabber.TrayHost";
    private const uint WmNull = 0x0000, WmClose = 0x0010, WmDestroy = 0x0002, WmHotKey = 0x0312, WmAppTray = 0x8000 + 42, WmAppIpc = 0x8000 + 43;
    private const uint NimAdd = 0, NimModify = 1, NimDelete = 2, NimSetVersion = 4;
    private const uint NifMessage = 0x01, NifIcon = 0x02, NifTip = 0x04;
    private const uint NotifyIconVersion4 = 4, IconId = 1;
    private const uint WmLButtonUp = 0x0202, WmRButtonUp = 0x0205, WmContextMenu = 0x007B, NinSelect = 0x0400, NinKeySelect = 0x0401;
    private const uint MfString = 0x0000, MfSeparator = 0x0800, MfGrayed = 0x0001;
    private const uint TpmReturnCmd = 0x0100, TpmNonotify = 0x0080, TpmBottomAlign = 0x0020;

    private static readonly Dictionary<nint, SystemTrayHost> s_instances = [];
    private static readonly uint s_taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");
    private static bool s_classRegistered;

    private readonly Func<TrayMenuSnapshot> _getSnapshot;
    private readonly Action<TrayCommand> _onCommand;
    private readonly Func<int, bool> _onHotKey;
    private readonly Action? _onIpcWake;
    private readonly nint _hwnd;
    private readonly nint _activeIcon;
    private readonly nint _pausedIcon;
    private readonly bool _wantsTrayIcon;
    private bool _iconInstalled;
    private bool _disposed;

    public nint Hwnd => _hwnd;
    public bool IsTrayIconInstalled => _iconInstalled;

    public SystemTrayHost(
        bool installTrayIcon,
        Func<TrayMenuSnapshot> getSnapshot,
        Action<TrayCommand> onCommand,
        Func<int, bool> onHotKey,
        Action? onIpcWake = null)
    {
        _getSnapshot = getSnapshot;
        _onCommand = onCommand;
        _onHotKey = onHotKey;
        _onIpcWake = onIpcWake;
        _wantsTrayIcon = installTrayIcon;
        EnsureClassRegistered();
        _hwnd = CreateWindowExW(0, ClassName, "Windows Tabber", 0x00CF0000u, 0, 0, 0, 0, 0, 0, GetModuleHandleW(null), 0);
        if (_hwnd == 0) { throw new InvalidOperationException("Failed to create hidden agent message window."); }
        s_instances[_hwnd] = this;
        _activeIcon = CreateBadgeIcon(paused: false);
        _pausedIcon = CreateBadgeIcon(paused: true);
        if (_wantsTrayIcon) { AddOrRestoreTrayIcon(); }
    }

    public void PostIpcWake()
    {
        if (!_disposed && _hwnd != 0)
        {
            _ = PostMessageW(_hwnd, WmAppIpc, 0, 0);
        }
    }

    public void RefreshStatus()
    {
        if (_disposed || !_iconInstalled) { return; }
        TrayMenuSnapshot snap = _getSnapshot();
        NotifyIconDataW data = BuildNotifyData(snap.IsPaused, FormatTooltip(snap));
        _ = Shell_NotifyIconW(NimModify, &data);
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        if (_iconInstalled)
        {
            NotifyIconDataW data = new() { Size = (uint)sizeof(NotifyIconDataW), Hwnd = _hwnd, Id = IconId };
            _ = Shell_NotifyIconW(NimDelete, &data);
            _iconInstalled = false;
        }

        s_instances.Remove(_hwnd);
        if (_hwnd != 0) { _ = DestroyWindow(_hwnd); }
        if (_activeIcon != 0) { _ = DestroyIcon(_activeIcon); }
        if (_pausedIcon != 0) { _ = DestroyIcon(_pausedIcon); }
    }

    private void AddOrRestoreTrayIcon()
    {
        TrayMenuSnapshot snap = _getSnapshot();
        NotifyIconDataW data = BuildNotifyData(snap.IsPaused, FormatTooltip(snap));
        if (Shell_NotifyIconW(NimAdd, &data))
        {
            data.TimeoutOrVersion = NotifyIconVersion4;
            _ = Shell_NotifyIconW(NimSetVersion, &data);
            _iconInstalled = true;
        }
    }

    private NotifyIconDataW BuildNotifyData(bool paused, string tooltip)
    {
        NotifyIconDataW data = new()
        {
            Size = (uint)sizeof(NotifyIconDataW),
            Hwnd = _hwnd,
            Id = IconId,
            Flags = NifMessage | NifIcon | NifTip,
            CallbackMessage = WmAppTray,
            Icon = paused ? _pausedIcon : _activeIcon
        };
        int count = Math.Min(tooltip.Length, 127);
        for (int i = 0; i < count; i++) { data.Tip[i] = tooltip[i]; }
        data.Tip[count] = '\0';
        return data;
    }

    private static string FormatTooltip(TrayMenuSnapshot snap)
    {
        string state = snap.IsPaused ? "Paused" : $"{snap.GroupCount} {(snap.GroupCount == 1 ? "group" : "groups")}";
        return snap.Warnings.Count > 0 ? $"Windows Tabber ({state}, warning)" : $"Windows Tabber ({state})";
    }

    private void ShowContextMenu()
    {
        TrayMenuSnapshot snap = _getSnapshot();
        nint menu = CreatePopupMenu();
        if (menu == 0) { return; }
        try
        {
            string status = snap.IsPaused ? "Paused — new grouping disabled" : $"{snap.GroupCount} {(snap.GroupCount == 1 ? "group" : "groups")} active";
            _ = AppendMenuW(menu, MfString | MfGrayed, 0, status);
            for (int i = 0; i < Math.Min(snap.Warnings.Count, 2); i++)
            {
                _ = AppendMenuW(menu, MfString | MfGrayed, 0, "⚠ " + snap.Warnings[i]);
            }
            _ = AppendMenuW(menu, MfSeparator, 0, null);
            _ = AppendMenuW(menu, MfString, (nuint)TrayCommand.CommandPalette, "Command palette…");
            _ = AppendMenuW(menu, MfString | (snap.IsPaused ? MfGrayed : 0u), (nuint)TrayCommand.GroupWith, "Group with…");
            _ = AppendMenuW(menu, MfString | (snap.GroupCount == 0 ? MfGrayed : 0u), (nuint)TrayCommand.SaveWorkspace, "Save active group as workspace…");
            _ = AppendMenuW(menu, MfString, (nuint)TrayCommand.TogglePause, snap.IsPaused ? "Resume new grouping" : "Pause new grouping");
            _ = AppendMenuW(menu, MfString | (snap.GroupCount == 0 ? MfGrayed : 0u), (nuint)TrayCommand.UngroupAll, "Ungroup all");
            _ = AppendMenuW(menu, MfSeparator, 0, null);
            _ = AppendMenuW(menu, MfString, (nuint)TrayCommand.OpenSettings, "Settings…");
            _ = AppendMenuW(menu, MfString, (nuint)TrayCommand.OpenSettingsJson, "Open settings.json");
            _ = AppendMenuW(menu, MfString, (nuint)TrayCommand.ReloadSettings, "Reload settings");
            _ = AppendMenuW(menu, MfString, (nuint)TrayCommand.ExportDiagnostics, "Export diagnostics bundle…");
            _ = AppendMenuW(menu, MfSeparator, 0, null);
            _ = AppendMenuW(menu, MfString, (nuint)TrayCommand.Exit, "Exit");

            _ = SetForegroundWindow(_hwnd);
            if (GetCursorPos(out NativePoint pt))
            {
                uint cmd = TrackPopupMenuEx(menu, TpmReturnCmd | TpmNonotify | TpmBottomAlign, pt.X, pt.Y, _hwnd, 0);
                _ = PostMessageW(_hwnd, WmNull, 0, 0);
                if (cmd != 0 && Enum.IsDefined(typeof(TrayCommand), (int)cmd)) { _onCommand((TrayCommand)cmd); }
            }
        }
        finally
        {
            _ = DestroyMenu(menu);
        }
    }

    private static nint CreateBadgeIcon(bool paused)
    {
        const int size = 16;
        uint[] pixels = new uint[size * size];
        uint bg = paused ? 0xFF6B7280u : 0xFF7C3AEDu; // ARGB matching assets/icon.svg
        uint fg = paused ? 0xFFD1D5DBu : 0xFFFFFFFFu;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                bool cornerCut = (x == 0 || x == size - 1) && (y == 0 || y == size - 1);
                if (!cornerCut) { pixels[(y * size) + x] = bg; }
            }
        }

        // Draw two minimalist overlapping tab bars inside the 16x16 badge.
        for (int x = 3; x <= 12; x++) { pixels[(5 * size) + x] = fg; pixels[(6 * size) + x] = fg; }
        for (int x = 3; x <= 12; x++) { pixels[(10 * size) + x] = fg; }
        pixels[(7 * size) + 3] = fg; pixels[(8 * size) + 3] = fg; pixels[(9 * size) + 3] = fg;
        pixels[(7 * size) + 12] = fg; pixels[(8 * size) + 12] = fg; pixels[(9 * size) + 12] = fg;

        fixed (uint* pBits = pixels)
        {
            nint colorBmp = CreateBitmap(size, size, 1, 32, pBits);
            nint maskBmp = CreateBitmap(size, size, 1, 1, null);
            try
            {
                IconInfo info = new() { IsIcon = 1, ColorBitmap = colorBmp, MaskBitmap = maskBmp };
                return CreateIconIndirect(&info);
            }
            finally
            {
                if (colorBmp != 0) { _ = DeleteObject(colorBmp); }
                if (maskBmp != 0) { _ = DeleteObject(maskBmp); }
            }
        }
    }

    private static void EnsureClassRegistered()
    {
        if (s_classRegistered) { return; }
        fixed (char* name = ClassName)
        {
            WndClassExW cls = new() { Size = (uint)sizeof(WndClassExW), WndProc = &WndProc, Instance = GetModuleHandleW(null), ClassName = name };
            if (RegisterClassExW(&cls) == 0) { throw new InvalidOperationException("Failed to register tray host window class."); }
        }
        s_classRegistered = true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        try
        {
            if (!s_instances.TryGetValue(hwnd, out SystemTrayHost? self)) { return DefWindowProcW(hwnd, msg, wParam, lParam); }
            if (msg == WmHotKey) { return self._onHotKey((int)wParam) ? 0 : DefWindowProcW(hwnd, msg, wParam, lParam); }
            if (msg == WmAppIpc) { self._onIpcWake?.Invoke(); return 0; }
            if (msg == WmAppTray)
            {
                uint ev = (uint)(lParam & 0xFFFF);
                if (ev is WmLButtonUp or WmRButtonUp or WmContextMenu or NinSelect or NinKeySelect) { self.ShowContextMenu(); return 0; }
            }
            if (s_taskbarCreatedMsg != 0 && msg == s_taskbarCreatedMsg && self._wantsTrayIcon) { self.AddOrRestoreTrayIcon(); return 0; }
            if (msg == WmClose) { self._onCommand(TrayCommand.Exit); return 0; }
            if (msg == WmDestroy) { s_instances.Remove(hwnd); return 0; }
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
        catch { return DefWindowProcW(hwnd, msg, wParam, lParam); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct IconInfo { public int IsIcon; public uint XHot, YHot; public nint MaskBitmap, ColorBitmap; }
    [StructLayout(LayoutKind.Sequential)] private struct WndClassExW { public uint Size, Style; public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> WndProc; public int ClsExtra, WndExtra; public nint Instance, Icon, Cursor, Background; public char* MenuName, ClassName; public nint SmallIcon; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconDataW
    {
        public uint Size; public nint Hwnd; public uint Id, Flags, CallbackMessage; public nint Icon;
        public fixed char Tip[128]; public uint State, StateMask; public fixed char Info[256];
        public uint TimeoutOrVersion; public fixed char InfoTitle[64]; public uint InfoFlags;
        public Guid GuidItem; public nint BalloonIcon;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern nint GetModuleHandleW(char* name);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessageW(string msg);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern ushort RegisterClassExW(WndClassExW* cls);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint DefWindowProcW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool PostMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetCursorPos(out NativePoint pt);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern bool AppendMenuW(nint menu, uint flags, nuint id, string? text);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern uint TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint hwnd, nint tpm);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint CreateIconIndirect(IconInfo* info);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyIcon(nint icon);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern nint CreateBitmap(int w, int h, uint planes, uint bpp, void* bits);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern bool DeleteObject(nint obj);
    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIconW(uint message, NotifyIconDataW* data);
}
