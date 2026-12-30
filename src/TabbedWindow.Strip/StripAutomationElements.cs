using System.Runtime.InteropServices.Marshalling;
using TabbedWindow.Core;
using Windows.Win32.UI.Accessibility;

namespace TabbedWindow.Strip;

internal sealed unsafe partial class StripAutomationHost
{
    private const int EPointer = unchecked((int)0x80004003);

    [GeneratedComClass]
    internal sealed partial class StripRootProvider(StripAutomationHost host)
        : IUiaRawElementProviderSimple, IUiaRawElementProviderFragment, IUiaRawElementProviderFragmentRoot
    {
        public int GetProviderOptions(int* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = 2; return 0; }
        public int GetPatternProvider(int patternId, nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = 0; return 0; }
        public int GetHostRawElementProvider(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = host.GetHostProvider(); return 0; }

        public int GetPropertyValue(int propertyId, UiaVariant* pRetVal)
        {
            if (pRetVal is null) { return EPointer; }
            *pRetVal = propertyId switch
            {
                (int)UIA_PROPERTY_ID.UIA_ControlTypePropertyId => UiaVariant.FromInt((int)UIA_CONTROLTYPE_ID.UIA_TabControlTypeId),
                (int)UIA_PROPERTY_ID.UIA_NamePropertyId => UiaVariant.FromString("Window Tab Strip"),
                (int)UIA_PROPERTY_ID.UIA_AutomationIdPropertyId => UiaVariant.FromString("TabbedWindowStripRoot"),
                (int)UIA_PROPERTY_ID.UIA_IsControlElementPropertyId => UiaVariant.FromBool(true),
                (int)UIA_PROPERTY_ID.UIA_IsContentElementPropertyId => UiaVariant.FromBool(true),
                (int)UIA_PROPERTY_ID.UIA_IsEnabledPropertyId => UiaVariant.FromBool(true),
                (int)UIA_PROPERTY_ID.UIA_IsKeyboardFocusablePropertyId => UiaVariant.FromBool(false),
                _ => UiaVariant.Empty
            };
            return 0;
        }

        public int Navigate(int direction, nint* pRetVal)
        {
            if (pRetVal is null) { return EPointer; }
            *pRetVal = direction switch
            {
                3 when host.Tabs.Count > 0 => GetComPointer(host.Tabs[0], IidFragment),
                3 when host.VisibleButtons is [var first, ..] => GetComPointer(first, IidFragment),
                4 when host.VisibleButtons is [.., var last] => GetComPointer(last, IidFragment),
                4 when host.Tabs.Count > 0 => GetComPointer(host.Tabs[^1], IidFragment),
                _ => 0
            };
            return 0;
        }

        public int GetRuntimeId(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = 0; return 0; }
        public int GetBoundingRectangle(UiaRect* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = host.GetWindowScreenRect(); return 0; }
        public int GetEmbeddedFragmentRoots(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = 0; return 0; }
        public int SetFocus() => 0;
        public int GetFragmentRoot(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = GetComPointer(this, IidFragmentRoot); return 0; }
        public int ElementProviderFromPoint(double x, double y, nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = host.HitTestProvider(x, y); return 0; }
        public int GetFocus(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = 0; return 0; }
    }

    [GeneratedComClass]
    internal sealed partial class TabItemProvider(StripAutomationHost host, int index, TabStripItem item)
        : IUiaRawElementProviderSimple, IUiaRawElementProviderFragment, IUiaSelectionItemProvider
    {
        public CloseButtonProvider CloseButton { get; } = new(host, index, item);

        public int GetProviderOptions(int* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = 2; return 0; }
        public int GetHostRawElementProvider(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = 0; return 0; }

        public int GetPatternProvider(int patternId, nint* pRetVal)
        {
            if (pRetVal is null) { return EPointer; }
            *pRetVal = patternId == (int)UIA_PATTERN_ID.UIA_SelectionItemPatternId
                ? GetComPointer(this, IidSelectionItem)
                : 0;
            return 0;
        }

        public int GetPropertyValue(int propertyId, UiaVariant* pRetVal)
        {
            if (pRetVal is null) { return EPointer; }
            string title = string.IsNullOrWhiteSpace(item.Title) ? "Window" : item.Title;
            if (item.IsPinned) { title += ", Pinned"; }
            if (!string.IsNullOrWhiteSpace(item.AutoGroupedRuleName)) { title += $", Auto-grouped by {item.AutoGroupedRuleName}"; }
            if (item.IsUnresponsive) { title += " (Not responding)"; }
            *pRetVal = propertyId switch
            {
                (int)UIA_PROPERTY_ID.UIA_ControlTypePropertyId => UiaVariant.FromInt((int)UIA_CONTROLTYPE_ID.UIA_TabItemControlTypeId),
                (int)UIA_PROPERTY_ID.UIA_NamePropertyId => UiaVariant.FromString(title),
                (int)UIA_PROPERTY_ID.UIA_AutomationIdPropertyId => UiaVariant.FromString($"TabItem_{index}"),
                (int)UIA_PROPERTY_ID.UIA_IsControlElementPropertyId => UiaVariant.FromBool(true),
                (int)UIA_PROPERTY_ID.UIA_IsContentElementPropertyId => UiaVariant.FromBool(true),
                (int)UIA_PROPERTY_ID.UIA_IsEnabledPropertyId => UiaVariant.FromBool(true),
                (int)UIA_PROPERTY_ID.UIA_IsOffscreenPropertyId => UiaVariant.FromBool(host.GetTabScreenRect(index).IsEmpty),
                (int)UIA_PROPERTY_ID.UIA_IsKeyboardFocusablePropertyId => UiaVariant.FromBool(true),
                _ => UiaVariant.Empty
            };
            return 0;
        }

        public int Navigate(int direction, nint* pRetVal)
        {
            if (pRetVal is null) { return EPointer; }
            *pRetVal = direction switch
            {
                0 => GetComPointer(host.Root, IidFragment),
                1 when index + 1 < host.Tabs.Count => GetComPointer(host.Tabs[index + 1], IidFragment),
                1 when host.VisibleButtons is [var first, ..] => GetComPointer(first, IidFragment),
                2 when index - 1 >= 0 => GetComPointer(host.Tabs[index - 1], IidFragment),
                3 or 4 when !item.IsPinned => GetComPointer(CloseButton, IidFragment),
                _ => 0
            };
            return 0;
        }

        public int GetRuntimeId(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = UiaNativeMethods.CreateRuntimeIdSafeArray(unchecked((int)item.Identity.Hwnd), 0); return 0; }
        public int GetBoundingRectangle(UiaRect* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = ToUiaRect(host.GetTabScreenRect(index)); return 0; }
        public int GetEmbeddedFragmentRoots(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = 0; return 0; }
        public int SetFocus() { host.OnSelect(item.Identity); return 0; }
        public int GetFragmentRoot(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = GetComPointer(host.Root, IidFragmentRoot); return 0; }

        public int Select() { host.OnSelect(item.Identity); return 0; }
        public int AddToSelection() => Select();
        public int RemoveFromSelection() => 0;
        public int GetIsSelected(int* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = item.IsActive ? 1 : 0; return 0; }
        public int GetSelectionContainer(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = GetComPointer(host.Root, IidSimple); return 0; }
    }

    [GeneratedComClass]
    internal sealed partial class CloseButtonProvider(StripAutomationHost host, int index, TabStripItem item)
        : IUiaRawElementProviderSimple, IUiaRawElementProviderFragment, IUiaInvokeProvider
    {
        public int GetProviderOptions(int* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = 2; return 0; }
        public int GetHostRawElementProvider(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = 0; return 0; }

        public int GetPatternProvider(int patternId, nint* pRetVal)
        {
            if (pRetVal is null) { return EPointer; }
            *pRetVal = patternId == (int)UIA_PATTERN_ID.UIA_InvokePatternId
                ? GetComPointer(this, IidInvoke)
                : 0;
            return 0;
        }

        public int GetPropertyValue(int propertyId, UiaVariant* pRetVal)
        {
            if (pRetVal is null) { return EPointer; }
            string title = string.IsNullOrWhiteSpace(item.Title) ? "Window" : item.Title;
            if (item.IsUnresponsive) { title += " (Not responding)"; }
            *pRetVal = propertyId switch
            {
                (int)UIA_PROPERTY_ID.UIA_ControlTypePropertyId => UiaVariant.FromInt((int)UIA_CONTROLTYPE_ID.UIA_ButtonControlTypeId),
                (int)UIA_PROPERTY_ID.UIA_NamePropertyId => UiaVariant.FromString($"Close {title}"),
                (int)UIA_PROPERTY_ID.UIA_AutomationIdPropertyId => UiaVariant.FromString($"CloseTabButton_{index}"),
                (int)UIA_PROPERTY_ID.UIA_IsControlElementPropertyId => UiaVariant.FromBool(true),
                (int)UIA_PROPERTY_ID.UIA_IsContentElementPropertyId => UiaVariant.FromBool(false),
                (int)UIA_PROPERTY_ID.UIA_IsEnabledPropertyId => UiaVariant.FromBool(true),
                (int)UIA_PROPERTY_ID.UIA_IsOffscreenPropertyId => UiaVariant.FromBool(host.GetCloseScreenRect(index).IsEmpty),
                _ => UiaVariant.Empty
            };
            return 0;
        }

        public int Navigate(int direction, nint* pRetVal)
        {
            if (pRetVal is null) { return EPointer; }
            *pRetVal = direction == 0 && index < host.Tabs.Count
                ? GetComPointer(host.Tabs[index], IidFragment)
                : 0;
            return 0;
        }

        public int GetRuntimeId(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = UiaNativeMethods.CreateRuntimeIdSafeArray(unchecked((int)item.Identity.Hwnd), 1); return 0; }
        public int GetBoundingRectangle(UiaRect* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = ToUiaRect(host.GetCloseScreenRect(index)); return 0; }
        public int GetEmbeddedFragmentRoots(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = 0; return 0; }
        public int SetFocus() => 0;
        public int GetFragmentRoot(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = GetComPointer(host.Root, IidFragmentRoot); return 0; }

        public int Invoke() { host.OnClose(item.Identity); return 0; }
    }

    [GeneratedComClass]
    internal sealed partial class StripButtonProvider(StripAutomationHost host, GroupAction action, string automationId, Func<string> getName, Func<PixelRect> getScreenRect)
        : IUiaRawElementProviderSimple, IUiaRawElementProviderFragment, IUiaInvokeProvider
    {
        public PixelRect ScreenRect => getScreenRect();
        public bool IsVisible => !ScreenRect.IsEmpty;

        public int GetProviderOptions(int* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = 2; return 0; }
        public int GetHostRawElementProvider(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = 0; return 0; }

        public int GetPatternProvider(int patternId, nint* pRetVal)
        {
            if (pRetVal is null) { return EPointer; }
            *pRetVal = patternId == (int)UIA_PATTERN_ID.UIA_InvokePatternId
                ? GetComPointer(this, IidInvoke)
                : 0;
            return 0;
        }

        public int GetPropertyValue(int propertyId, UiaVariant* pRetVal)
        {
            if (pRetVal is null) { return EPointer; }
            *pRetVal = propertyId switch
            {
                (int)UIA_PROPERTY_ID.UIA_ControlTypePropertyId => UiaVariant.FromInt((int)UIA_CONTROLTYPE_ID.UIA_ButtonControlTypeId),
                (int)UIA_PROPERTY_ID.UIA_NamePropertyId => UiaVariant.FromString(getName()),
                (int)UIA_PROPERTY_ID.UIA_AutomationIdPropertyId => UiaVariant.FromString(automationId),
                (int)UIA_PROPERTY_ID.UIA_IsControlElementPropertyId => UiaVariant.FromBool(true),
                (int)UIA_PROPERTY_ID.UIA_IsContentElementPropertyId => UiaVariant.FromBool(true),
                (int)UIA_PROPERTY_ID.UIA_IsEnabledPropertyId => UiaVariant.FromBool(true),
                (int)UIA_PROPERTY_ID.UIA_IsOffscreenPropertyId => UiaVariant.FromBool(!IsVisible),
                (int)UIA_PROPERTY_ID.UIA_IsKeyboardFocusablePropertyId => UiaVariant.FromBool(false),
                _ => UiaVariant.Empty
            };
            return 0;
        }

        public int Navigate(int direction, nint* pRetVal)
        {
            if (pRetVal is null) { return EPointer; }
            IReadOnlyList<StripButtonProvider> buttons = host.VisibleButtons;
            int index = buttons.ToList().IndexOf(this);
            *pRetVal = direction switch
            {
                0 => GetComPointer(host.Root, IidFragment),
                1 when index >= 0 && index + 1 < buttons.Count => GetComPointer(buttons[index + 1], IidFragment),
                2 when index > 0 => GetComPointer(buttons[index - 1], IidFragment),
                2 when host.Tabs.Count > 0 => GetComPointer(host.Tabs[^1], IidFragment),
                _ => 0
            };
            return 0;
        }

        public int GetRuntimeId(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = UiaNativeMethods.CreateRuntimeIdSafeArray(9999, 1 + (int)action); return 0; }
        public int GetBoundingRectangle(UiaRect* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = ToUiaRect(ScreenRect); return 0; }
        public int GetEmbeddedFragmentRoots(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = 0; return 0; }
        public int SetFocus() => 0;
        public int GetFragmentRoot(nint* pRetVal) { if (pRetVal is null) { return EPointer; } *pRetVal = GetComPointer(host.Root, IidFragmentRoot); return 0; }

        public int Invoke() { if (IsVisible) { host.OnGroupAction(action); } return 0; }
    }
}
