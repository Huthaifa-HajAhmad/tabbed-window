using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;
using TabbedWindow.Core;

namespace TabbedWindow.Strip;

/// <summary>
/// Thin Win32 window-creation, Z-order, and coordinate-conversion helpers for <see cref="NativeStripWindow"/>.
/// </summary>
internal static unsafe class StripWindowInterop
{
    private const string WindowClassName = "TabbedWindow.StripWindow";
    private static bool s_classRegistered;

    public static void EnsureClassRegistered(delegate* unmanaged[Stdcall]<HWND, uint, WPARAM, LPARAM, LRESULT> wndProc)
    {
        if (s_classRegistered) { return; }
        fixed (char* className = WindowClassName)
        {
            WNDCLASSEXW cls = new()
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                style = WNDCLASS_STYLES.CS_DBLCLKS,
                lpfnWndProc = wndProc,
                hInstance = PInvoke.GetModuleHandle((PCWSTR)null),
                hCursor = PInvoke.LoadCursor(HINSTANCE.Null, PInvoke.IDC_ARROW),
                lpszClassName = className
            };
            if (PInvoke.RegisterClassEx(&cls) == 0)
            {
                throw new InvalidOperationException("Failed to register tab strip window class.");
            }
        }

        s_classRegistered = true;
    }

    public static nint CreateStripHwnd(PixelRect bounds)
    {
        fixed (char* className = WindowClassName)
        fixed (char* title = "Tabbed Window Strip")
        {
            HWND hwnd = PInvoke.CreateWindowEx(
                WINDOW_EX_STYLE.WS_EX_NOACTIVATE | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOREDIRECTIONBITMAP,
                className,
                title,
                WINDOW_STYLE.WS_POPUP | WINDOW_STYLE.WS_CLIPCHILDREN,
                bounds.Left,
                bounds.Top,
                Math.Max(1, bounds.Width),
                Math.Max(1, bounds.Height),
                HWND.Null,
                HMENU.Null,
                PInvoke.GetModuleHandle((PCWSTR)null),
                null);
            return hwnd.IsNull
                ? throw new InvalidOperationException("Failed to create tab strip HWND.")
                : (nint)hwnd.Value;
        }
    }

    /// <summary>Returns false when there is no visible app window to place the strip above.</summary>
    public static bool SetZOrderAbove(nint stripHwnd, nint anchorHwnd)
    {
        if (anchorHwnd == 0 || !PInvoke.IsWindow((HWND)anchorHwnd) || PInvoke.IsIconic((HWND)anchorHwnd))
        {
            return false;
        }

        HWND prev = PInvoke.GetWindow((HWND)anchorHwnd, GET_WINDOW_CMD.GW_HWNDPREV);
        // Already sitting immediately above the anchor; avoid promoting above unrelated foreground windows.
        if (!prev.IsNull && (nint)prev.Value == stripHwnd) { return true; }

        HWND insertAfter = HWND.Null; // HWND_TOP
        if (!prev.IsNull)
        {
            bool prevIsTopmost = (PInvoke.GetWindowLong(prev, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE) & (int)WINDOW_EX_STYLE.WS_EX_TOPMOST) != 0;
            insertAfter = prevIsTopmost ? HWND.Null : prev;
        }

        PInvoke.SetWindowPos(
            (HWND)stripHwnd,
            insertAfter,
            0,
            0,
            0,
            0,
            SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE
            | SET_WINDOW_POS_FLAGS.SWP_NOMOVE
            | SET_WINDOW_POS_FLAGS.SWP_NOSIZE
            | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
        return true;
    }

    public static PixelRect ToScreenRect(nint hwnd, PixelRect clientRect)
    {
        System.Drawing.Point tl = new(clientRect.Left, clientRect.Top);
        System.Drawing.Point br = new(clientRect.Right, clientRect.Bottom);
        PInvoke.ClientToScreen((HWND)hwnd, &tl);
        PInvoke.ClientToScreen((HWND)hwnd, &br);
        return new PixelRect(tl.X, tl.Y, br.X, br.Y);
    }
}
