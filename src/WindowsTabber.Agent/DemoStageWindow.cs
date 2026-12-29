using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using WindowsTabber.Core;

namespace WindowsTabber.Agent;

/// <summary>
/// Non-activating background stage window for the interactive Phase 0 demo.
/// Draws bright color blocks behind the strip (to make backdrop tiers obvious)
/// and clickable controls to toggle Modes A/B/C and Backdrops 1/2/3 live.
/// </summary>
internal sealed unsafe class DemoStageWindow : IDisposable
{
    private const string ClassName = "WindowsTabber.DemoStage";
    private const int StageX = 80, StageY = 60, StageW = 960, StageH = 720;
    private const uint WmMouseActivate = 0x0021, WmPaint = 0x000F, WmLButtonDown = 0x0201, WmDestroy = 0x0002;
    private const int MaNoActivate = 3;

    private static readonly Dictionary<nint, DemoStageWindow> s_instances = [];
    private static bool s_registered;

    private readonly record struct StageButton(int Left, int Top, int Right, int Bottom, string Label, Action OnClick, Func<bool> IsActive);

    private readonly nint _hwnd;
    private readonly List<StageButton> _buttons = [];
    private InactiveWindowMode _mode;
    private BackdropTier _tier;
    private bool _disposed;

    public nint Hwnd => _hwnd;

    public DemoStageWindow(
        InactiveWindowMode initialMode,
        BackdropTier initialTier,
        Action<InactiveWindowMode> onModeSelected,
        Action<BackdropTier> onBackdropSelected,
        Action onReset)
    {
        _mode = initialMode;
        _tier = initialTier;
        RegisterButtons(onModeSelected, onBackdropSelected, onReset);
        EnsureClassRegistered();
        _hwnd = CreateWindowExW(
            0x08000080u, // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
            ClassName, "Windows Tabber Demo Stage",
            0x82000000u, // WS_POPUP | WS_CLIPCHILDREN
            StageX, StageY, StageW, StageH, 0, 0, GetModuleHandleW(null), 0);
        if (_hwnd == 0) { throw new InvalidOperationException("Failed to create demo stage window."); }
        s_instances[_hwnd] = this;
        ShowWindow(_hwnd, 4); // SW_SHOWNOACTIVATE
        UpdateWindow(_hwnd);
    }

    public void UpdateSelection(InactiveWindowMode mode, BackdropTier tier)
    {
        _mode = mode;
        _tier = tier;
        InvalidateRect(_hwnd, 0, true);
    }

    public void PushBehind(nint targetHwnd) =>
        SetWindowPos(_hwnd, targetHwnd, 0, 0, 0, 0, 0x0213u); // SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE | SWP_NOOWNERZORDER

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        s_instances.Remove(_hwnd);
        if (_hwnd != 0) { DestroyWindow(_hwnd); }
    }

    private void RegisterButtons(Action<InactiveWindowMode> onMode, Action<BackdropTier> onTier, Action onReset)
    {
        _buttons.Add(new(180, 615, 340, 650, "A: Stacked", () => onMode(InactiveWindowMode.Stacked), () => _mode == InactiveWindowMode.Stacked));
        _buttons.Add(new(352, 615, 535, 650, "B: Hide on Drag", () => onMode(InactiveWindowMode.StackedMinimizeOnDrag), () => _mode == InactiveWindowMode.StackedMinimizeOnDrag));
        _buttons.Add(new(547, 615, 710, 650, "C: Minimized", () => onMode(InactiveWindowMode.AlwaysMinimized), () => _mode == InactiveWindowMode.AlwaysMinimized));

        _buttons.Add(new(180, 662, 340, 697, "1: Live Glass", () => onTier(BackdropTier.SystemTransient), () => _tier == BackdropTier.SystemTransient));
        _buttons.Add(new(352, 662, 535, 697, "2: Wallpaper", () => onTier(BackdropTier.BlurredWallpaper), () => _tier == BackdropTier.BlurredWallpaper));
        _buttons.Add(new(547, 662, 710, 697, "3: Solid", () => onTier(BackdropTier.SolidThemed), () => _tier == BackdropTier.SolidThemed));
        _buttons.Add(new(742, 662, 910, 697, "Reset Scene", onReset, () => false));
    }

    private static void EnsureClassRegistered()
    {
        if (s_registered) { return; }
        fixed (char* name = ClassName)
        {
            WndClassExW cls = new()
            {
                Size = (uint)sizeof(WndClassExW),
                WndProc = &WndProc,
                Instance = GetModuleHandleW(null),
                Cursor = LoadCursorW(0, (nint)32512),
                ClassName = name
            };
            if (RegisterClassExW(&cls) == 0) { throw new InvalidOperationException("Failed to register demo stage class."); }
        }
        s_registered = true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static nint WndProc(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        try { return s_instances.TryGetValue(hwnd, out DemoStageWindow? self) ? self.HandleMessage(hwnd, msg, wParam, lParam) : DefWindowProcW(hwnd, msg, wParam, lParam); }
        catch { return DefWindowProcW(hwnd, msg, wParam, lParam); }
    }

    private nint HandleMessage(nint hwnd, uint msg, nuint wParam, nint lParam)
    {
        switch (msg)
        {
            case WmMouseActivate: return MaNoActivate;
            case WmPaint: Paint(hwnd); return 0;
            case WmLButtonDown:
                int x = unchecked((short)(lParam & 0xFFFF));
                int y = unchecked((short)((lParam >> 16) & 0xFFFF));
                foreach (StageButton b in _buttons)
                {
                    if (x >= b.Left && x < b.Right && y >= b.Top && y < b.Bottom) { b.OnClick(); break; }
                }
                return 0;
            case WmDestroy: s_instances.Remove(hwnd); return 0;
            default: return DefWindowProcW(hwnd, msg, wParam, lParam);
        }
    }

    private void Paint(nint hwnd)
    {
        PaintStruct ps;
        nint hdc = BeginPaint(hwnd, &ps);
        try
        {
            FillBox(hdc, 0, 0, StageW, StageH, 0x00231F1Fu);
            // High-contrast vertical color blocks sit directly behind the strip to make glass blur unmistakable.
            uint[] blocks = [0x003A38D9u, 0x00EB6325u, 0x004AA316u, 0x0008B3EAu, 0x00D938A8u, 0x008A5A1Eu];
            int blockW = StageW / blocks.Length;
            for (int i = 0; i < blocks.Length; i++) { FillBox(hdc, i * blockW, 0, (i + 1) * blockW, 180, blocks[i]); }
            FillBox(hdc, 0, 180, StageW, 595, 0x002A2626u);
            _ = SetBkMode(hdc, 1); // TRANSPARENT
            _ = SetTextColor(hdc, 0x00E4E4E7u);
            DrawLabel(hdc, 28, 622, 165, 650, "Inactive tabs:", 0x0000u);
            DrawLabel(hdc, 28, 669, 165, 697, "Backdrop tier:", 0x0000u);
            DrawLabel(hdc, 28, 590, 930, 614, "Click tabs, drag title bar or empty strip space, or toggle A/B/C and 1/2/3 live (zero restart).", 0x0000u);

            foreach (StageButton b in _buttons)
            {
                bool active = b.IsActive();
                FillBox(hdc, b.Left, b.Top, b.Right, b.Bottom, active ? 0x00E5464Fu : 0x003B3636u);
                _ = SetTextColor(hdc, active ? 0x00FFFFFFu : 0x00E4E4E7u);
                DrawLabel(hdc, b.Left, b.Top, b.Right, b.Bottom, b.Label, 0x0025u); // DT_CENTER | DT_VCENTER | DT_SINGLELINE
            }
        }
        finally
        {
            EndPaint(hwnd, &ps);
        }
    }

    private static void FillBox(nint hdc, int left, int top, int right, int bottom, uint colorRef)
    {
        NativeRect r = new() { Left = left, Top = top, Right = right, Bottom = bottom };
        nint brush = CreateSolidBrush(colorRef);
        _ = FillRect(hdc, &r, brush);
        _ = DeleteObject(brush);
    }

    private static void DrawLabel(nint hdc, int left, int top, int right, int bottom, string text, uint flags)
    {
        NativeRect r = new() { Left = left, Top = top, Right = right, Bottom = bottom };
        fixed (char* ptr = text) { _ = DrawTextW(hdc, ptr, text.Length, &r, flags); }
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct PaintStruct { public nint Hdc; public int Erase; public NativeRect Paint; public int Restore; public int IncUpdate; public fixed byte Reserved[32]; }
    [StructLayout(LayoutKind.Sequential)] private struct WndClassExW { public uint Size, Style; public delegate* unmanaged[Stdcall]<nint, uint, nuint, nint, nint> WndProc; public int ClsExtra, WndExtra; public nint Instance, Icon, Cursor, Background; public char* MenuName, ClassName; public nint SmallIcon; }

    [DllImport("kernel32.dll", ExactSpelling = true)] private static extern nint GetModuleHandleW(char* name);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern ushort RegisterClassExW(WndClassExW* cls);
    [DllImport("user32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(uint exStyle, string cls, string title, uint style, int x, int y, int w, int h, nint parent, nint menu, nint inst, nint param);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool ShowWindow(nint hwnd, int cmd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool UpdateWindow(nint hwnd);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool InvalidateRect(nint hwnd, nint rect, bool erase);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint DefWindowProcW(nint hwnd, uint msg, nuint wParam, nint lParam);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint LoadCursorW(nint inst, nint name);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint BeginPaint(nint hwnd, PaintStruct* ps);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool EndPaint(nint hwnd, PaintStruct* ps);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int FillRect(nint hdc, NativeRect* rect, nint brush);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern int DrawTextW(nint hdc, char* text, int count, NativeRect* rect, uint format);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern nint CreateSolidBrush(uint color);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern int SetBkMode(nint hdc, int mode);
    [DllImport("gdi32.dll", ExactSpelling = true)] private static extern uint SetTextColor(nint hdc, uint color);
}
