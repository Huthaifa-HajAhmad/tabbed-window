using System.Globalization;
using TabbedWindow.Core;
using TabbedWindow.Platform;
using TabbedWindow.Strip;

namespace TabbedWindow.Agent;

/// <summary>
/// Opens the search popup for its three uses: the command palette, "Group with…" and the
/// list of tabs that do not fit in the strip.
/// </summary>
internal sealed class PickerCoordinator : IDisposable
{
    private static readonly PixelRect s_fallbackAnchor = new(260, 200, 900, 600);
    private readonly AgentHost _host;
    private readonly SearchablePickerWindow _picker = new();

    public PickerCoordinator(AgentHost host)
    {
        _host = host;
        _host.IconLoaded += _picker.RefreshRows;
    }

    public void ApplyVisualOptions(StripVisualOptions options) => _picker.ApplyVisualOptions(options);

    public bool PreTranslateKey(uint message, nuint wParam) => _picker.PreTranslateKey(message, wParam);

    public void ShowPalette(TabGroup? activeGroup, HotkeyConfig hotkeys, WorkspaceDocument workspaces, PaletteActions actions)
    {
        nint foreground = WindowInspector.GetForegroundHwnd();
        PaletteMenuModel model = new CommandPaletteBuilder(_host, hotkeys, actions).Build(activeGroup, workspaces);
        PixelRect anchor = activeGroup?.ActiveMember.Bounds ?? WindowInspector.TryGetExtendedFrameBounds(foreground) ?? s_fallbackAnchor;
        _picker.Show(anchor, WindowInspector.GetWindowDpi(foreground), "Search tabs and commands", model.Items, foreground, StillSameWindow(foreground),
            chosen =>
            {
                if (!model.Actions.TryGetValue(chosen.Id, out Action? action)) { return false; }
                action();
                return true;
            },
            centered: true);
    }

    public void ShowGroupWith()
    {
        if (_host.IsPaused) { return; }
        nint activeHwnd = WindowInspector.GetForegroundHwnd();
        if (WindowInspector.TryGetIdentity(activeHwnd) is not { } activeId || !_host.IsGroupEligible(activeHwnd)) { return; }

        Dictionary<string, WindowIdentity> targets = [];
        List<PickerItem> items = [];
        foreach (GroupableWindowInfo window in _host.GetGroupableCandidates(activeHwnd))
        {
            string key = window.Identity.Hwnd.ToString(CultureInfo.InvariantCulture);
            targets[key] = window.Identity;
            string app = Path.GetFileNameWithoutExtension(window.ProcessName);
            items.Add(new PickerItem(key, string.IsNullOrWhiteSpace(window.Title) ? app : window.Title, app, Section: "Open windows", Icon: () => _host.GetIcon(window.Identity.Hwnd)));
        }

        PixelRect anchor = WindowInspector.TryGetExtendedFrameBounds(activeHwnd) ?? s_fallbackAnchor;
        _picker.Show(anchor, WindowInspector.GetWindowDpi(activeHwnd), "Group this window with…", items, activeHwnd, StillSameWindow(activeHwnd),
            chosen =>
            {
                if (!targets.TryGetValue(chosen.Id, out WindowIdentity target) || !IsSameWindow(target) || !IsSameWindow(activeId)) { return false; }
                _host.AttachPair(target.Hwnd, activeId.Hwnd, activateIncoming: true);
                return true;
            },
            centered: true, emptyText: items.Count == 0 ? "No other window can join right now" : "No matches");
    }

    public void ShowTabList(Guid groupId, PixelRect anchor)
    {
        if (_host.State.FindGroupById(groupId) is not { } group) { return; }
        nint foreground = WindowInspector.GetForegroundHwnd();
        Dictionary<string, WindowIdentity> targets = [];
        List<PickerItem> items = [];
        foreach (TabMember member in group.Members)
        {
            nint hwnd = member.Identity.Hwnd;
            string key = hwnd.ToString(CultureInfo.InvariantCulture);
            targets[key] = member.Identity;
            bool isCurrent = member.Identity == group.ActiveWindow;
            string hint = isCurrent ? "Current" : member.IsUnresponsive ? "Not responding" : member.IsPinned ? "Pinned" : string.Empty;
            items.Add(new PickerItem(key, member.DisplayTitle, hint, isCurrent, Icon: () => _host.GetIcon(hwnd)));
        }

        _picker.Show(anchor, group.ActiveMember.Dpi, "Search these tabs", items, foreground, StillSameWindow(foreground),
            chosen =>
            {
                if (!targets.TryGetValue(chosen.Id, out WindowIdentity target) || _host.State.FindGroupById(groupId)?.FindMember(target) is null || !IsSameWindow(target)) { return false; }
                _host.RequestSwitch(groupId, target);
                return true;
            });
    }

    public void Dispose()
    {
        _host.IconLoaded -= _picker.RefreshRows;
        _picker.Dispose();
    }

    // Windows can reuse a window handle after its window closes, so the full identity is compared again.
    private static bool IsSameWindow(WindowIdentity id) => WindowInspector.TryGetIdentity(id.Hwnd) == id;

    private static Func<nint, bool> StillSameWindow(nint hwnd)
    {
        WindowIdentity? before = WindowInspector.TryGetIdentity(hwnd);
        return current => before is { } id && WindowInspector.TryGetIdentity(current) == id;
    }
}
