using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using TabbedWindow.Core;

namespace TabbedWindow.Strip;

internal sealed record StripAutomationCallbacks(
    Func<int, PixelRect> GetTabScreenRect,
    Func<int, PixelRect> GetCloseScreenRect,
    Func<PixelRect> GetOverflowScreenRect,
    Func<PixelRect> GetAddScreenRect,
    Func<int> GetOverflowCount,
    Action<WindowIdentity> OnSelect,
    Action<WindowIdentity> OnClose,
    Action<GroupAction> OnGroupAction);

/// <summary>
/// Provides the bounded UI Automation tree for a tab strip:
/// Root (Tab) -> TabItem children (ISelectionItemProvider) -> Close Button (IInvokeProvider),
/// plus an Overflow Button when tabs exceed the strip width, and an Add Button (both IInvokeProvider).
/// </summary>
internal sealed unsafe partial class StripAutomationHost
{
    internal static readonly StrategyBasedComWrappers Wrappers = new();
    internal static readonly Guid IidSimple = new("d6dd68d1-86fd-4332-8666-9abedea2d24c");
    internal static readonly Guid IidFragment = new("f7063da8-8359-439c-9297-bbc5299a7d87");
    internal static readonly Guid IidFragmentRoot = new("620ce2a5-ab8f-40a9-86cb-de3c75599b58");
    internal static readonly Guid IidSelectionItem = new("2acad808-b2d4-452d-a407-91ff1ad167b2");
    internal static readonly Guid IidInvoke = new("54fcb24b-e18e-47a2-b4d3-eccbe77599a2");

    private readonly nint _hwnd;
    private readonly StripAutomationCallbacks _callbacks;
    private readonly StripRootProvider _root;
    private readonly StripButtonProvider _overflowButton, _addButton;
    private TabStripViewModel _viewModel = new(Guid.Empty, [], false);
    private List<TabItemProvider> _tabs = [];
    private bool _uiaExposed;

    internal StripRootProvider Root => _root;
    internal IReadOnlyList<StripButtonProvider> VisibleButtons => [.. new[] { _overflowButton, _addButton }.Where(b => b.IsVisible)];
    internal IReadOnlyList<TabItemProvider> Tabs => _tabs;
    internal TabStripViewModel ViewModel => _viewModel;
    internal Action<WindowIdentity> OnSelect => _callbacks.OnSelect;
    internal Action<WindowIdentity> OnClose => _callbacks.OnClose;
    internal Action<GroupAction> OnGroupAction => _callbacks.OnGroupAction;
    internal PixelRect GetTabScreenRect(int index) => _callbacks.GetTabScreenRect(index);
    internal PixelRect GetCloseScreenRect(int index) => _callbacks.GetCloseScreenRect(index);

    public StripAutomationHost(nint hwnd, StripAutomationCallbacks callbacks)
    {
        _hwnd = hwnd;
        _callbacks = callbacks;
        _root = new StripRootProvider(this);
        _overflowButton = new StripButtonProvider(this, GroupAction.ShowAllTabs, "TabStripOverflowButton", () => $"Show {callbacks.GetOverflowCount()} more tabs", callbacks.GetOverflowScreenRect);
        _addButton = new StripButtonProvider(this, GroupAction.AddWindow, "TabStripAddButton", () => "Add a window to this group", callbacks.GetAddScreenRect);
    }

    public void UpdateModel(TabStripViewModel model)
    {
        DisconnectTabs();
        _viewModel = model;
        _tabs = [.. model.Items.Select((item, index) => new TabItemProvider(this, index, item))];
    }

    public void Disconnect()
    {
        if (!_uiaExposed)
        {
            _tabs.Clear();
            return;
        }

        DisconnectTabs();
        DisconnectProvider(_overflowButton);
        DisconnectProvider(_addButton);
        DisconnectProvider(_root);
        // Clear Windows UI Automation's internal HWND-to-provider map as documented for teardown.
        _ = PInvoke.UiaReturnRawElementProvider((HWND)_hwnd, default, default, null);
        _uiaExposed = false;
    }

    public void RaiseSelectionChanged(int activeIndex)
    {
        if (!PInvoke.UiaClientsAreListening() || activeIndex < 0 || activeIndex >= _tabs.Count)
        {
            return;
        }

        _uiaExposed = true;
        nint rawSimple = GetComPointer(_tabs[activeIndex], IidSimple);
        if (rawSimple == 0) { return; }
        try
        {
            PInvoke.UiaRaiseAutomationEvent(
                (Windows.Win32.UI.Accessibility.IRawElementProviderSimple*)rawSimple,
                UIA_EVENT_ID.UIA_SelectionItem_ElementSelectedEventId);
        }
        finally
        {
            Marshal.Release(rawSimple);
        }
    }

    public void RaiseNotice(string message)
    {
        if (!PInvoke.UiaClientsAreListening() || string.IsNullOrWhiteSpace(message)) { return; }
        _uiaExposed = true;
        nint rawRoot = GetComPointer(_root, IidSimple);
        if (rawRoot == 0) { return; }
        try { UiaNativeMethods.RaiseActionNotice(rawRoot, message); }
        finally { Marshal.Release(rawRoot); }
    }

    public LRESULT HandleWmGetObject(WPARAM wParam, LPARAM lParam)
    {
        if ((int)lParam.Value != PInvoke.UiaRootObjectId) { return default; }
        _uiaExposed = true;
        nint rawRoot = GetComPointer(_root, IidSimple);
        if (rawRoot == 0) { return default; }
        try
        {
            return PInvoke.UiaReturnRawElementProvider(
                (HWND)_hwnd, wParam, lParam, (Windows.Win32.UI.Accessibility.IRawElementProviderSimple*)rawRoot);
        }
        finally
        {
            Marshal.Release(rawRoot);
        }
    }

    internal nint HitTestProvider(double x, double y)
    {
        int px = (int)Math.Round(x);
        int py = (int)Math.Round(y);
        if (VisibleButtons.FirstOrDefault(b => b.ScreenRect.Contains(px, py)) is { } button) { return GetComPointer(button, IidFragment); }
        for (int i = 0; i < _tabs.Count; i++)
        {
            bool isPinned = i < _viewModel.Items.Count && _viewModel.Items[i].IsPinned;
            if (!isPinned && _callbacks.GetCloseScreenRect(i).Contains(px, py)) { return GetComPointer(_tabs[i].CloseButton, IidFragment); }
            if (_callbacks.GetTabScreenRect(i).Contains(px, py)) { return GetComPointer(_tabs[i], IidFragment); }
        }
        return 0;
    }

    internal nint GetHostProvider()
    {
        Windows.Win32.UI.Accessibility.IRawElementProviderSimple* host = null;
        return PInvoke.UiaHostProviderFromHwnd((HWND)_hwnd, &host).Succeeded ? (nint)host : 0;
    }

    internal UiaRect GetWindowScreenRect()
    {
        RECT rect;
        return PInvoke.GetWindowRect((HWND)_hwnd, &rect)
            ? new UiaRect { Left = rect.left, Top = rect.top, Width = rect.right - rect.left, Height = rect.bottom - rect.top }
            : default;
    }

    internal static UiaRect ToUiaRect(PixelRect r) =>
        new() { Left = r.Left, Top = r.Top, Width = r.Width, Height = r.Height };

    internal static nint GetComPointer(object provider, Guid iid)
    {
        nint unk = Wrappers.GetOrCreateComInterfaceForObject(provider, CreateComInterfaceFlags.None);
        try { return Marshal.QueryInterface(unk, iid, out nint typed) >= 0 ? typed : 0; }
        finally { Marshal.Release(unk); }
    }

    private void DisconnectTabs()
    {
        if (!_uiaExposed)
        {
            _tabs.Clear();
            return;
        }

        for (int i = 0; i < _tabs.Count; i++)
        {
            DisconnectProvider(_tabs[i].CloseButton);
            DisconnectProvider(_tabs[i]);
        }
        _tabs.Clear();
    }

    private static void DisconnectProvider(object provider)
    {
        nint raw = GetComPointer(provider, IidSimple);
        if (raw == 0) { return; }
        try { _ = PInvoke.UiaDisconnectProvider((Windows.Win32.UI.Accessibility.IRawElementProviderSimple*)raw); }
        finally { Marshal.Release(raw); }
    }
}
