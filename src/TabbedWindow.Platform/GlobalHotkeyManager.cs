using System.Runtime.InteropServices;
using TabbedWindow.Core;

namespace TabbedWindow.Platform;

public enum HotkeyAction
{
    NextTab = 1,
    PreviousTab = 2,
    MoveTabLeft = 3,
    MoveTabRight = 4,
    GroupWith = 5,
    ShowOverflow = 6,
    DetachTab = 7,
    UngroupGroup = 8,
    CommandPalette = 9,
    ReopenGroup = 10
}

public sealed record ParsedHotkey(uint Modifiers, uint VirtualKey, string DisplayText);

/// <summary>
/// Registers global hotkeys against the hidden ordinary top-level agent HWND using MOD_NOREPEAT
/// (a flag preventing held keys from firing repeatedly). Group-local shortcuts register only while
/// a grouped window is foreground so normal app shortcuts stay untouched.
/// </summary>
public sealed class GlobalHotkeyManager : IDisposable
{
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint ModWin = 0x0008;
    private const uint ModNoRepeat = 0x4000;

    private readonly nint _hwnd;
    private readonly Action<HotkeyAction> _onTriggered;
    private readonly Dictionary<HotkeyAction, ParsedHotkey> _bindings = [];
    private readonly Dictionary<HotkeyAction, int> _registeredIds = [];
    private readonly Dictionary<HotkeyAction, string> _conflicts = [];
    private bool _groupShortcutsActive;
    private bool _paused;
    private bool _disposed;

    public IReadOnlyList<string> Conflicts => [.. _conflicts.Values];

    public GlobalHotkeyManager(nint messageHwnd, Action<HotkeyAction> onTriggered)
    {
        _hwnd = messageHwnd;
        _onTriggered = onTriggered;
    }

    public void ApplyConfig(HotkeyConfig config)
    {
        UnregisterAll();
        _bindings.Clear();
        _conflicts.Clear();

        RegisterBinding(HotkeyAction.NextTab, config.NextTab);
        RegisterBinding(HotkeyAction.PreviousTab, config.PreviousTab);
        RegisterBinding(HotkeyAction.MoveTabLeft, config.MoveTabLeft);
        RegisterBinding(HotkeyAction.MoveTabRight, config.MoveTabRight);
        RegisterBinding(HotkeyAction.GroupWith, config.GroupWith);
        RegisterBinding(HotkeyAction.ShowOverflow, config.ShowOverflow);
        RegisterBinding(HotkeyAction.DetachTab, config.DetachTab);
        RegisterBinding(HotkeyAction.UngroupGroup, config.UngroupGroup);
        RegisterBinding(HotkeyAction.CommandPalette, config.CommandPalette);
        RegisterBinding(HotkeyAction.ReopenGroup, config.ReopenGroup);

        SyncRegistrations();
    }

    public void SetState(bool groupShortcutsActive, bool paused)
    {
        if (_groupShortcutsActive == groupShortcutsActive && _paused == paused) { return; }
        _groupShortcutsActive = groupShortcutsActive;
        _paused = paused;
        SyncRegistrations();
    }

    public bool HandleWmHotkey(int id)
    {
        if (_disposed) { return false; }
        if (!Enum.IsDefined(typeof(HotkeyAction), id)) { return false; }
        _onTriggered((HotkeyAction)id);
        return true;
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        UnregisterAll();
    }

    public static bool TryParse(string? text, out ParsedHotkey? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(text)) { return false; }
        string[] parts = text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length < 2) { return false; }

        uint mods = ModNoRepeat;
        uint vk = 0;
        for (int i = 0; i < parts.Length; i++)
        {
            string token = parts[i].ToUpperInvariant();
            if (TryMapModifier(token, out uint modFlag)) { mods |= modFlag; }
            else if (vk == 0 && TryMapVirtualKey(token, out uint mapped)) { vk = mapped; }
            else { return false; }
        }

        if (vk == 0 || (mods & ~ModNoRepeat) == 0 || vk == 0x7B) { return false; } // Reject F12 (debugger-reserved).
        parsed = new ParsedHotkey(mods, vk, text.Trim());
        return true;
    }

    private static bool TryMapModifier(string token, out uint flag)
    {
        flag = token switch
        {
            "WIN" or "LWIN" or "META" => ModWin,
            "ALT" or "MENU" => ModAlt,
            "CTRL" or "CONTROL" => ModControl,
            "SHIFT" => ModShift,
            _ => 0
        };
        return flag != 0;
    }

    private void RegisterBinding(HotkeyAction action, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) { return; }
        if (TryParse(raw, out ParsedHotkey? parsed) && parsed is not null)
        {
            _bindings[action] = parsed;
        }
        else
        {
            _conflicts[action] = $"Invalid hotkey '{raw}' for {action}.";
        }
    }

    private void SyncRegistrations()
    {
        if (_disposed || _hwnd == 0) { return; }
        foreach ((HotkeyAction action, ParsedHotkey binding) in _bindings)
        {
            bool shouldBeRegistered = action == HotkeyAction.CommandPalette
                ? true
                : action is HotkeyAction.GroupWith or HotkeyAction.ReopenGroup
                    ? !_paused
                    : _groupShortcutsActive;
            bool isRegistered = _registeredIds.ContainsKey(action);

            if (shouldBeRegistered && !isRegistered)
            {
                int id = (int)action;
                if (RegisterHotKey(_hwnd, id, binding.Modifiers, binding.VirtualKey))
                {
                    _registeredIds[action] = id;
                    _conflicts.Remove(action);
                }
                else
                {
                    _conflicts[action] = $"Could not register {binding.DisplayText} for {action} (already in use).";
                }
            }
            else if (!shouldBeRegistered && isRegistered)
            {
                _ = UnregisterHotKey(_hwnd, _registeredIds[action]);
                _registeredIds.Remove(action);
            }
        }
    }

    private void UnregisterAll()
    {
        foreach (int id in _registeredIds.Values)
        {
            _ = UnregisterHotKey(_hwnd, id);
        }

        _registeredIds.Clear();
    }

    private static bool TryMapVirtualKey(string token, out uint vk)
    {
        if (token.Length == 1 && char.IsAsciiLetterOrDigit(token[0])) { vk = token[0]; return true; }
        vk = token switch
        {
            "PGUP" or "PAGEUP" or "PRIOR" => 0x21,
            "PGDN" or "PAGEDOWN" or "NEXT" => 0x22,
            "END" => 0x23,
            "HOME" => 0x24,
            "LEFT" => 0x25,
            "UP" => 0x26,
            "RIGHT" => 0x27,
            "DOWN" => 0x28,
            "TAB" => 0x09,
            "SPACE" => 0x20,
            "F1" => 0x70, "F2" => 0x71, "F3" => 0x72, "F4" => 0x73,
            "F5" => 0x74, "F6" => 0x75, "F7" => 0x76, "F8" => 0x77,
            "F9" => 0x78, "F10" => 0x79, "F11" => 0x7A,
            _ => 0
        };
        return vk != 0;
    }

    [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool RegisterHotKey(nint hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool UnregisterHotKey(nint hWnd, int id);
}
