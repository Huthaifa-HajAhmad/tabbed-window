using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace WindowsTabber.Platform;

public enum ObservedWinEventKind
{
    ForegroundChanged,
    MoveSizeStart,
    MoveSizeEnd,
    MinimizeStart,
    MinimizeEnd,
    LocationChanged,
    NameChanged,
    Destroyed,
    WindowShown
}

/// <summary>
/// Out-of-process WinEvent observer using SetWinEventHook (no DLL injection).
/// Scopes high-frequency LOCATIONCHANGE hooks to grouped PIDs to avoid desktop floods.
/// Must be created, flushed, and disposed on the single UI thread.
/// </summary>
public sealed unsafe class WinEventMonitor : IDisposable
{
    private static WinEventMonitor? s_active;

    private const uint EventObjectShow = 0x8002;
    private readonly Action<ObservedWinEventKind, nint> _callback;
    private readonly List<HWINEVENTHOOK> _globalHooks = [];
    private readonly Dictionary<uint, HWINEVENTHOOK> _pidLocationHooks = [];
    private readonly HashSet<nint> _pendingLocationHwnds = [];
    private HWINEVENTHOOK _showHook;
    private bool _disposed;

    public WinEventMonitor(Action<ObservedWinEventKind, nint> callback)
    {
        if (s_active is not null)
        {
            throw new InvalidOperationException("Only one WinEventMonitor instance may be active per process.");
        }

        _callback = callback;
        s_active = this;
        try
        {
            InstallGlobalHooks();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void SetAutoGroupingHookEnabled(bool enabled)
    {
        if (_disposed) { return; }
        if (enabled && _showHook.IsNull)
        {
            _showHook = PInvoke.SetWinEventHook(
                EventObjectShow, EventObjectShow, HMODULE.Null, &OnWinEvent, 0, 0,
                PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
        }
        else if (!enabled && !_showHook.IsNull)
        {
            PInvoke.UnhookWinEvent(_showHook);
            _showHook = default;
        }
    }

    public void SetTrackedPids(IReadOnlySet<uint> pids)
    {
        List<uint> toRemove = [.. _pidLocationHooks.Keys.Where(pid => !pids.Contains(pid))];
        foreach (uint pid in toRemove)
        {
            PInvoke.UnhookWinEvent(_pidLocationHooks[pid]);
            _pidLocationHooks.Remove(pid);
        }

        foreach (uint pid in pids)
        {
            if (_pidLocationHooks.ContainsKey(pid))
            {
                continue;
            }

            HWINEVENTHOOK hook = PInvoke.SetWinEventHook(
                PInvoke.EVENT_OBJECT_LOCATIONCHANGE,
                PInvoke.EVENT_OBJECT_LOCATIONCHANGE,
                HMODULE.Null,
                &OnWinEvent,
                pid,
                0,
                PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
            if (!hook.IsNull)
            {
                _pidLocationHooks[pid] = hook;
            }
        }
    }

    public void FlushPendingLocations()
    {
        if (_pendingLocationHwnds.Count == 0)
        {
            return;
        }

        List<nint> batch = [.. _pendingLocationHwnds];
        _pendingLocationHwnds.Clear();
        for (int i = 0; i < batch.Count; i++)
        {
            _callback(ObservedWinEventKind.LocationChanged, batch[i]);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_showHook.IsNull)
        {
            PInvoke.UnhookWinEvent(_showHook);
            _showHook = default;
        }

        foreach (HWINEVENTHOOK hook in _pidLocationHooks.Values)
        {
            PInvoke.UnhookWinEvent(hook);
        }

        _pidLocationHooks.Clear();

        foreach (HWINEVENTHOOK hook in _globalHooks)
        {
            PInvoke.UnhookWinEvent(hook);
        }

        _globalHooks.Clear();
        _pendingLocationHwnds.Clear();
        if (ReferenceEquals(s_active, this))
        {
            s_active = null;
        }
    }

    private void InstallGlobalHooks()
    {
        AddGlobalHook(PInvoke.EVENT_SYSTEM_FOREGROUND, PInvoke.EVENT_SYSTEM_FOREGROUND);
        AddGlobalHook(PInvoke.EVENT_SYSTEM_MOVESIZESTART, PInvoke.EVENT_SYSTEM_MOVESIZEEND);
        AddGlobalHook(PInvoke.EVENT_SYSTEM_MINIMIZESTART, PInvoke.EVENT_SYSTEM_MINIMIZEEND);
        AddGlobalHook(PInvoke.EVENT_OBJECT_DESTROY, PInvoke.EVENT_OBJECT_DESTROY);
        AddGlobalHook(PInvoke.EVENT_OBJECT_NAMECHANGE, PInvoke.EVENT_OBJECT_NAMECHANGE);
    }

    private void AddGlobalHook(uint eventMin, uint eventMax)
    {
        HWINEVENTHOOK hook = PInvoke.SetWinEventHook(
            eventMin,
            eventMax,
            HMODULE.Null,
            &OnWinEvent,
            0,
            0,
            PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
        if (!hook.IsNull)
        {
            _globalHooks.Add(hook);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void OnWinEvent(
        HWINEVENTHOOK hook,
        uint eventType,
        HWND hwnd,
        int idObject,
        int idChild,
        uint idEventThread,
        uint eventTime)
    {
        // Never let a managed exception escape a native Win32 callback (that would abort the process).
        try
        {
            WinEventMonitor? self = s_active;
            if (self is null || hwnd.IsNull || idObject != (int)OBJECT_IDENTIFIER.OBJID_WINDOW || idChild != 0)
            {
                return;
            }

            nint handle = (nint)hwnd.Value;
            if (eventType == PInvoke.EVENT_OBJECT_LOCATIONCHANGE)
            {
                self._pendingLocationHwnds.Add(handle);
                return;
            }

            ObservedWinEventKind? kind = eventType switch
            {
                PInvoke.EVENT_SYSTEM_FOREGROUND => ObservedWinEventKind.ForegroundChanged,
                PInvoke.EVENT_SYSTEM_MOVESIZESTART => ObservedWinEventKind.MoveSizeStart,
                PInvoke.EVENT_SYSTEM_MOVESIZEEND => ObservedWinEventKind.MoveSizeEnd,
                PInvoke.EVENT_SYSTEM_MINIMIZESTART => ObservedWinEventKind.MinimizeStart,
                PInvoke.EVENT_SYSTEM_MINIMIZEEND => ObservedWinEventKind.MinimizeEnd,
                PInvoke.EVENT_OBJECT_NAMECHANGE => ObservedWinEventKind.NameChanged,
                PInvoke.EVENT_OBJECT_DESTROY => ObservedWinEventKind.Destroyed,
                EventObjectShow => ObservedWinEventKind.WindowShown,
                _ => null
            };

            if (kind is { } mapped)
            {
                self._callback(mapped, handle);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Trace.WriteLine($"WinEventMonitor callback error: {ex.Message}");
        }
    }
}
