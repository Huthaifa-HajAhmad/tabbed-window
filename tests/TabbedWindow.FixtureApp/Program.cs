using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace TabbedWindow.FixtureApp;

internal sealed record FixtureReadyInfo(long Hwnd, int Pid);

[JsonSerializable(typeof(FixtureReadyInfo))]
internal sealed partial class FixtureJsonContext : JsonSerializerContext;

internal static unsafe class Program
{
    public const uint HangMessage = 0x8001; // WM_APP + 1
    public const uint ShowModalMessage = 0x8002; // WM_APP + 2
    public const uint CloseModalMessage = 0x8003; // WM_APP + 3
    private const uint WmPaint = 0x000F;
    private const uint WmClose = 0x0010;
    private const uint WmDestroy = 0x0002;
    private const uint WmGetMinMaxInfo = 0x0024;
    private const string ClassName = "TabbedWindow.FixtureWindow";
    private const string ModalClassName = "TabbedWindow.FixtureModal";

    private static FixtureOptions s_options = FixtureOptions.Parse([]);
    private static HWND s_modalHwnd;
    private static bool s_modalRegistered;

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool EnableWindow(nint hWnd, bool bEnable);

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(nint hWnd, uint attribute, uint* value, uint size);

    [STAThread]
    private static int Main(string[] args)
    {
        s_options = FixtureOptions.Parse(args);
        if (!RegisterWindowClass())
        {
            return 1;
        }

        HWND hwnd = CreateMainWindow();
        if (hwnd.IsNull)
        {
            return 2;
        }

        if (s_options.Translucent)
        {
            PInvoke.SetLayeredWindowAttributes(hwnd, default, s_options.Alpha, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        }

        if (s_options.TitleBarColorRef is { } titleBarColor)
        {
            _ = DwmSetWindowAttribute((nint)hwnd.Value, 35, &titleBarColor, sizeof(uint)); // DWMWA_CAPTION_COLOR
        }

        PInvoke.ShowWindow(hwnd, SHOW_WINDOW_CMD.SW_SHOW);
        // Ensure visibility even when launched under an inherited STARTF_USESHOWWINDOW = SW_HIDE.
        PInvoke.SetWindowPos(hwnd, HWND.Null, 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW);
        PInvoke.UpdateWindow(hwnd);
        WriteReadyFile((nint)hwnd.Value);

        MSG msg;
        while (PInvoke.GetMessage(&msg, HWND.Null, 0, 0))
        {
            PInvoke.TranslateMessage(&msg);
            PInvoke.DispatchMessage(&msg);
        }

        return 0;
    }

    private static bool RegisterWindowClass()
    {
        fixed (char* name = ClassName)
        {
            WNDCLASSEXW cls = new()
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                style = WNDCLASS_STYLES.CS_HREDRAW | WNDCLASS_STYLES.CS_VREDRAW,
                lpfnWndProc = &WndProc,
                hInstance = PInvoke.GetModuleHandle((PCWSTR)null),
                hCursor = PInvoke.LoadCursor(HINSTANCE.Null, PInvoke.IDC_ARROW),
                lpszClassName = name
            };
            return PInvoke.RegisterClassEx(&cls) != 0;
        }
    }

    private static HWND CreateMainWindow()
    {
        WINDOW_EX_STYLE exStyle = s_options.Translucent ? WINDOW_EX_STYLE.WS_EX_LAYERED : 0;
        fixed (char* cls = ClassName)
        fixed (char* title = s_options.Title)
        {
            return PInvoke.CreateWindowEx(
                exStyle,
                cls,
                title,
                WINDOW_STYLE.WS_OVERLAPPEDWINDOW,
                s_options.X,
                s_options.Y,
                s_options.Width,
                s_options.Height,
                HWND.Null,
                HMENU.Null,
                PInvoke.GetModuleHandle((PCWSTR)null),
                null);
        }
    }

    private static void WriteReadyFile(nint hwnd)
    {
        if (string.IsNullOrWhiteSpace(s_options.ReadyFilePath))
        {
            return;
        }

        string? dir = Path.GetDirectoryName(s_options.ReadyFilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string json = JsonSerializer.Serialize(
            new FixtureReadyInfo(hwnd, Environment.ProcessId),
            FixtureJsonContext.Default.FixtureReadyInfo);
        string tmp = s_options.ReadyFilePath + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, s_options.ReadyFilePath, overwrite: true);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT WndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam)
    {
        try
        {
            switch (msg)
            {
                case WmGetMinMaxInfo:
                    MINMAXINFO* mmi = (MINMAXINFO*)lParam.Value;
                    mmi->ptMinTrackSize.X = s_options.MinWidth;
                    mmi->ptMinTrackSize.Y = s_options.MinHeight;
                    return default;
                case HangMessage:
                    int duration = wParam.Value > 0 ? (int)wParam.Value : s_options.HangMs;
                    if (duration > 0) { Thread.Sleep(duration); }
                    return default;
                case ShowModalMessage: OpenModal(hwnd); return default;
                case CloseModalMessage: CloseModal(hwnd); return default;
                case WmPaint: PaintWindow(hwnd); return default;
                case WmClose:
                    if (s_options.VetoClose) { return default; }
                    CloseModal(hwnd);
                    PInvoke.DestroyWindow(hwnd);
                    return default;
                case WmDestroy: CloseModal(hwnd); PInvoke.PostQuitMessage(0); return default;
                default: return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
            }
        }
        catch
        {
            return PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);
        }
    }

    private static void OpenModal(HWND owner)
    {
        if (!s_modalHwnd.IsNull) { return; }
        if (!s_modalRegistered)
        {
            fixed (char* name = ModalClassName)
            {
                WNDCLASSEXW cls = new()
                {
                    cbSize = (uint)sizeof(WNDCLASSEXW),
                    lpfnWndProc = &ModalWndProc,
                    hInstance = PInvoke.GetModuleHandle((PCWSTR)null),
                    hCursor = PInvoke.LoadCursor(HINSTANCE.Null, PInvoke.IDC_ARROW),
                    lpszClassName = name
                };
                if (PInvoke.RegisterClassEx(&cls) != 0) { s_modalRegistered = true; }
            }
        }
        _ = EnableWindow((nint)owner.Value, false);
        fixed (char* clsName = ModalClassName)
        fixed (char* title = "Fixture Modal Dialog")
        {
            s_modalHwnd = PInvoke.CreateWindowEx(0, clsName, title, WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_CAPTION | WINDOW_STYLE.WS_VISIBLE, 260, 260, 320, 160, owner, HMENU.Null, PInvoke.GetModuleHandle((PCWSTR)null), null);
        }
    }

    private static void CloseModal(HWND owner)
    {
        _ = EnableWindow((nint)owner.Value, true);
        if (!s_modalHwnd.IsNull) { _ = PInvoke.DestroyWindow(s_modalHwnd); s_modalHwnd = HWND.Null; }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static LRESULT ModalWndProc(HWND hwnd, uint msg, WPARAM wParam, LPARAM lParam) =>
        PInvoke.DefWindowProc(hwnd, msg, wParam, lParam);

    private static void PaintWindow(HWND hwnd)
    {
        PAINTSTRUCT ps;
        HDC hdc = PInvoke.BeginPaint(hwnd, &ps);
        RECT client;
        PInvoke.GetClientRect(hwnd, &client);

        // Allow explicit demo background colors so translucent bleed-through and peeking are unmistakable.
        uint bgColor = s_options.BackgroundColorRef ?? (s_options.Translucent ? 0x004A3828u : 0x00F6F6F6u);
        bool isDarkBg = s_options.Translucent || s_options.BackgroundColorRef is not null;
        uint fgColor = isDarkBg ? 0x00FFFFFFu : 0x00222222u;
        HBRUSH brush = PInvoke.CreateSolidBrush(new COLORREF(bgColor));
        _ = PInvoke.FillRect(hdc, &client, brush);
        PInvoke.DeleteObject(brush);

        PInvoke.SetBkMode(hdc, BACKGROUND_MODE.TRANSPARENT);
        PInvoke.SetTextColor(hdc, new COLORREF(fgColor));

        string subtitle = string.IsNullOrWhiteSpace(s_options.Subtitle)
            ? $"MinSize: {s_options.MinWidth}x{s_options.MinHeight}  Translucent: {s_options.Translucent}  VetoClose: {s_options.VetoClose}"
            : s_options.Subtitle;
        string body = $"{s_options.Title}\n\n{subtitle}";
        fixed (char* text = body)
        {
            RECT padded = new() { left = client.left + 20, top = client.top + 20, right = client.right - 20, bottom = client.bottom - 20 };
            _ = PInvoke.DrawText(hdc, new PWSTR(text), body.Length, &padded, DRAW_TEXT_FORMAT.DT_LEFT | DRAW_TEXT_FORMAT.DT_WORDBREAK);
        }

        PInvoke.EndPaint(hwnd, &ps);
    }
}
