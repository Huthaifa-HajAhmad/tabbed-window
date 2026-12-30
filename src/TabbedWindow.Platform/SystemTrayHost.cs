using TabbedWindow.Core;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace TabbedWindow.Platform;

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
    Exit = 10,
    OpenActivityLog = 11
}

/// <summary>
/// Hidden ordinary top-level window hosting the system tray icon (NOTIFYICON_VERSION_4, the modern
/// Windows tray callback format) and global WM_HOTKEY callbacks. Uses an ordinary top-level window
/// instead of HWND_MESSAGE (a message-only window) so Windows still delivers the TaskbarCreated
/// broadcast sent whenever File Explorer restarts.
/// </summary>
public sealed unsafe class SystemTrayHost : IDisposable
{
    private const string ClassName = "TabbedWindow.TrayHost";
    private const uint WmClose = 0x0010, WmDestroy = 0x0002, WmHotKey = 0x0312, WmAppTray = 0x8000 + 42, WmAppIpc = 0x8000 + 43;
    private const uint NimAdd = 0, NimModify = 1, NimDelete = 2, NimSetVersion = 4;
    private const uint NifMessage = 0x01, NifIcon = 0x02, NifTip = 0x04;
    private const uint NotifyIconVersion4 = 4, IconId = 1;
    private const uint WmContextMenu = 0x007B, NinSelect = 0x0400, NinKeySelect = 0x0401;

    private static readonly Dictionary<nint, SystemTrayHost> s_instances = [];
    private static readonly uint s_taskbarCreatedMsg = RegisterWindowMessageW("TaskbarCreated");
    private static bool s_classRegistered;

    private readonly Func<TrayMenuSnapshot> _getSnapshot;
    private readonly Action<TrayCommand> _onCommand;
    private readonly Func<int, bool> _onHotKey;
    private readonly Action? _onIpcWake;
    private readonly Func<TrayMenuSnapshot, int, int, TrayCommand?>? _showMenu;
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
        Action? onIpcWake = null,
        Func<TrayMenuSnapshot, int, int, TrayCommand?>? showMenu = null)
    {
        _getSnapshot = getSnapshot;
        _onCommand = onCommand;
        _onHotKey = onHotKey;
        _onIpcWake = onIpcWake;
        _showMenu = showMenu;
        _wantsTrayIcon = installTrayIcon;
        EnsureClassRegistered();
        _hwnd = CreateWindowExW(0, ClassName, "Tabbed Window", 0x00CF0000u, 0, 0, 0, 0, 0, 0, GetModuleHandleW(null), 0);
        if (_hwnd == 0) { throw new InvalidOperationException("Failed to create hidden agent message window."); }
        s_instances[_hwnd] = this;
        _activeIcon = AppIconLoader.Load(paused: false, AppIconLoader.SmallIconSize);
        _pausedIcon = AppIconLoader.Load(paused: true, AppIconLoader.SmallIconSize);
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
        string state = snap.IsPaused ? "Paused" : Plural.Of(snap.GroupCount, "group");
        return snap.Warnings.Count > 0 ? $"Tabbed Window ({state}, warning)" : $"Tabbed Window ({state})";
    }

    private void ShowContextMenu()
    {
        if (GetCursorPos(out NativePoint pt) && _showMenu?.Invoke(_getSnapshot(), pt.X, pt.Y) is { } command) { _onCommand(command); }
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
                // Windows also reports the raw mouse buttons. Reacting to them too would open the menu twice per click.
                if (ev is WmContextMenu or NinSelect or NinKeySelect) { self.ShowContextMenu(); return 0; }
            }
            if (s_taskbarCreatedMsg != 0 && msg == s_taskbarCreatedMsg && self._wantsTrayIcon) { self.AddOrRestoreTrayIcon(); return 0; }
            if (msg == WmClose) { self._onCommand(TrayCommand.Exit); return 0; }
            if (msg == WmDestroy) { s_instances.Remove(hwnd); return 0; }
            return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
        catch { return DefWindowProcW(hwnd, msg, wParam, lParam); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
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
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool PostMessageW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetCursorPos(out NativePoint pt);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyIcon(nint icon);
    [DllImport("shell32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIconW(uint message, NotifyIconDataW* data);
}
