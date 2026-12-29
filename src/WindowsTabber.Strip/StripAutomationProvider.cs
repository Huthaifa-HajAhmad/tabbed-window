using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using WindowsTabber.Core;

namespace WindowsTabber.Strip;

/// <summary>
/// Provides the bounded UI Automation tree for a tab strip:
/// Root (Tab) -> TabItem children (ISelectionItemProvider) -> Close Button child (IInvokeProvider).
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
    private readonly Func<int, PixelRect> _getTabScreenRect;
    private readonly Func<int, PixelRect> _getCloseScreenRect;
    private readonly Action<WindowIdentity> _onSelect;
    private readonly Action<WindowIdentity> _onClose;
    private readonly StripRootProvider _root;
    private TabStripViewModel _viewModel = new(Guid.Empty, [], false);
    private List<TabItemProvider> _tabs = [];
    private bool _uiaExposed;

    internal StripRootProvider Root => _root;
    internal IReadOnlyList<TabItemProvider> Tabs => _tabs;
    internal TabStripViewModel ViewModel => _viewModel;
    internal Action<WindowIdentity> OnSelect => _onSelect;
    internal Action<WindowIdentity> OnClose => _onClose;
    internal PixelRect GetTabScreenRect(int index) => _getTabScreenRect(index);
    internal PixelRect GetCloseScreenRect(int index) => _getCloseScreenRect(index);

    public StripAutomationHost(
        nint hwnd,
        Func<int, PixelRect> getTabScreenRect,
        Func<int, PixelRect> getCloseScreenRect,
        Action<WindowIdentity> onSelect,
        Action<WindowIdentity> onClose)
    {
        _hwnd = hwnd;
        _getTabScreenRect = getTabScreenRect;
        _getCloseScreenRect = getCloseScreenRect;
        _onSelect = onSelect;
        _onClose = onClose;
        _root = new StripRootProvider(this);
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
        for (int i = 0; i < _tabs.Count; i++)
        {
            bool isPinned = i < _viewModel.Items.Count && _viewModel.Items[i].IsPinned;
            if (!isPinned && _getCloseScreenRect(i).Contains(px, py)) { return GetComPointer(_tabs[i].CloseButton, IidFragment); }
            if (_getTabScreenRect(i).Contains(px, py)) { return GetComPointer(_tabs[i], IidFragment); }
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
