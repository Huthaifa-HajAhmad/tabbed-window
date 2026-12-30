using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Accessibility;
using TabbedWindow.Core;

namespace TabbedWindow.Integration.Tests;

internal sealed record UiaTabSnapshot(string Name, bool IsSelected, string AutomationId = "", bool IsOffscreen = false);

internal sealed record UiaStripAudit(
    int RootControlType,
    string RootAutomationId,
    List<UiaTabSnapshot> Tabs,
    bool OverflowButtonInvoked);

/// <summary>
/// Minimal UI Automation client using CsWin32 bindings to verify our strip's accessibility tree.
/// </summary>
internal static unsafe class UiaTestClient
{
    public static (int RootControlType, List<UiaTabSnapshot> Tabs) InspectStrip(nint stripHwnd, string? selectTabName = null)
    {
        UiaStripAudit audit = AuditStrip(stripHwnd, selectTabName, invokeOverflow: false);
        return (audit.RootControlType, audit.Tabs);
    }

    public static UiaStripAudit AuditStrip(nint stripHwnd, string? selectTabName = null, bool invokeOverflow = false)
    {
        HRESULT initHr = PInvoke.CoInitializeEx(null, COINIT.COINIT_MULTITHREADED);
        bool mustUninit = initHr.Succeeded;
        IUIAutomation* uia = null;
        IUIAutomationElement* root = null;
        IUIAutomationCondition* trueCond = null;
        IUIAutomationElementArray* children = null;

        try
        {
            Guid clsid = typeof(CUIAutomation).GUID;
            Guid iid = typeof(IUIAutomation).GUID;
            PInvoke.CoCreateInstance(&clsid, null, CLSCTX.CLSCTX_INPROC_SERVER, &iid, (void**)&uia).ThrowOnFailure();
            if (uia is null) { throw new InvalidOperationException("CUIAutomation returned null."); }

            root = uia->ElementFromHandle((HWND)stripHwnd);
            if (root is null) { throw new InvalidOperationException("ElementFromHandle returned null."); }
            int controlType = (int)root->CurrentControlType;
            string rootAutoId = ReadBstr(root->CurrentAutomationId);

            trueCond = uia->CreateTrueCondition();
            if (trueCond is null) { throw new InvalidOperationException("CreateTrueCondition returned null."); }

            children = root->FindAll(TreeScope.TreeScope_Children, trueCond);
            if (children is null) { throw new InvalidOperationException("FindAll returned null."); }

            List<UiaTabSnapshot> tabs = [];
            int count = children->Length;
            for (int i = 0; i < count; i++)
            {
                if (ReadChildTab(children, i, selectTabName) is { } tab) { tabs.Add(tab); }
            }

            bool overflowInvoked = invokeOverflow && TryInvokeOverflowViaNavigation(root, uia);
            return new UiaStripAudit(controlType, rootAutoId, tabs, overflowInvoked);
        }
        finally
        {
            if (children is not null) { children->Release(); }
            if (trueCond is not null) { trueCond->Release(); }
            if (root is not null) { root->Release(); }
            if (uia is not null) { uia->Release(); }
            if (mustUninit) { PInvoke.CoUninitialize(); }
        }
    }

    /// <summary>Finds a switch by its automation ID anywhere in the window and changes it. Returns false if it is not there.</summary>
    public static bool ToggleSwitch(nint windowHwnd, string automationId) =>
        VisitDescendants(windowHwnd, (nint element) => TryToggle((IUIAutomationElement*)element, automationId));

    /// <summary>Returns the visible place of a control on the screen, or null if it is not there.</summary>
    public static PixelRect? FindBounds(nint windowHwnd, string automationId)
    {
        PixelRect? found = null;
        _ = VisitDescendants(windowHwnd, (nint raw) =>
        {
            IUIAutomationElement* element = (IUIAutomationElement*)raw;
            if (ReadBstr(element->CurrentAutomationId) == automationId) { RECT r = element->CurrentBoundingRectangle; found = new PixelRect(r.left, r.top, r.right, r.bottom); }
            _ = element->Release();
            return found is not null;
        });
        return found;
    }

    /// <summary>Returns the name of every menu row, as a screen reader gets it.</summary>
    public static List<string> ReadNames(nint menuHwnd)
    {
        List<string> names = [];
        _ = VisitDescendants(menuHwnd, (nint raw) =>
        {
            IUIAutomationElement* element = (IUIAutomationElement*)raw;
            if (element->CurrentControlType == UIA_CONTROLTYPE_ID.UIA_MenuItemControlTypeId) { names.Add(ReadBstr(element->CurrentName)); }
            _ = element->Release();
            return false;
        });
        return names;
    }

    /// <summary>Visits every element in the window until the visitor returns true. The visitor must release its element.</summary>
    private static bool VisitDescendants(nint windowHwnd, Func<nint, bool> visit)
    {
        bool mustUninit = PInvoke.CoInitializeEx(null, COINIT.COINIT_MULTITHREADED).Succeeded;
        IUIAutomation* uia = null;
        IUIAutomationElement* root = null;
        IUIAutomationCondition* all = null;
        IUIAutomationElementArray* elements = null;
        try
        {
            Guid clsid = typeof(CUIAutomation).GUID;
            Guid iid = typeof(IUIAutomation).GUID;
            PInvoke.CoCreateInstance(&clsid, null, CLSCTX.CLSCTX_INPROC_SERVER, &iid, (void**)&uia).ThrowOnFailure();
            root = uia->ElementFromHandle((HWND)windowHwnd);
            all = uia->CreateTrueCondition();
            elements = root->FindAll(TreeScope.TreeScope_Descendants, all);
            for (int i = 0; i < elements->Length; i++)
            {
                if (visit((nint)elements->GetElement(i))) { return true; }
            }

            return false;
        }
        finally
        {
            if (elements is not null) { elements->Release(); }
            if (all is not null) { all->Release(); }
            if (root is not null) { root->Release(); }
            if (uia is not null) { uia->Release(); }
            if (mustUninit) { PInvoke.CoUninitialize(); }
        }
    }

    private static bool TryToggle(IUIAutomationElement* element, string automationId)
    {
        IUnknown* rawPattern = null;
        IUIAutomationTogglePattern* pattern = null;
        try
        {
            if (ReadBstr(element->CurrentAutomationId) != automationId) { return false; }
            rawPattern = element->GetCurrentPattern(UIA_PATTERN_ID.UIA_TogglePatternId);
            if (rawPattern is null) { return false; }
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface((nint)rawPattern, typeof(IUIAutomationTogglePattern).GUID, out nint ptr));
            pattern = (IUIAutomationTogglePattern*)ptr;
            pattern->Toggle();
            return true;
        }
        finally
        {
            if (pattern is not null) { pattern->Release(); }
            if (rawPattern is not null) { rawPattern->Release(); }
            element->Release();
        }
    }

    private static bool TryInvokeOverflowViaNavigation(IUIAutomationElement* root, IUIAutomation* uia)
    {
        IUIAutomationTreeWalker* walker = uia->RawViewWalker;
        if (walker is null) { return false; }
        IUIAutomationElement* last = null;
        try
        {
            last = walker->GetLastChildElement(root);
            while (last is not null && ReadBstr(last->CurrentAutomationId) != "TabStripOverflowButton")
            {
                IUIAutomationElement* previous = walker->GetPreviousSiblingElement(last);
                last->Release();
                last = previous;
            }

            return last is not null && TryInvoke(last);
        }
        finally
        {
            if (last is not null) { last->Release(); }
            walker->Release();
        }
    }

    private static bool TryInvoke(IUIAutomationElement* element)
    {
        IUnknown* rawPattern = element->GetCurrentPattern(UIA_PATTERN_ID.UIA_InvokePatternId);
        if (rawPattern is null) { return false; }
        IUIAutomationInvokePattern* pattern = null;
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface((nint)rawPattern, typeof(IUIAutomationInvokePattern).GUID, out nint ptr));
            pattern = (IUIAutomationInvokePattern*)ptr;
            pattern->Invoke();
            return true;
        }
        finally
        {
            if (pattern is not null) { pattern->Release(); }
            rawPattern->Release();
        }
    }

    private static string ReadBstr(BSTR bstr)
    {
        string value = bstr.ToString();
        if (bstr.Value is not null) { Marshal.FreeBSTR((nint)bstr.Value); }
        return value;
    }

    private static UiaTabSnapshot? ReadChildTab(IUIAutomationElementArray* children, int index, string? selectTabName)
    {
        IUIAutomationElement* child = children->GetElement(index);
        if (child is null) { return null; }
        try
        {
            string name = ReadBstr(child->CurrentName);
            string autoId = ReadBstr(child->CurrentAutomationId);
            bool offscreen = child->CurrentIsOffscreen.Value != 0;
            bool selected = ReadAndOptionallySelect(child, name, selectTabName);
            return new UiaTabSnapshot(name, selected, autoId, offscreen);
        }
        finally
        {
            child->Release();
        }
    }

    private static bool ReadAndOptionallySelect(IUIAutomationElement* element, string name, string? selectTabName)
    {
        IUnknown* rawPattern = element->GetCurrentPattern(UIA_PATTERN_ID.UIA_SelectionItemPatternId);
        if (rawPattern is null) { return false; }

        IUIAutomationSelectionItemPattern* pattern = null;
        try
        {
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface((nint)rawPattern, typeof(IUIAutomationSelectionItemPattern).GUID, out nint patPtr));
            pattern = (IUIAutomationSelectionItemPattern*)patPtr;
            if (selectTabName is not null && name == selectTabName) { pattern->Select(); }
            return pattern->CurrentIsSelected.Value != 0;
        }
        finally
        {
            if (pattern is not null) { pattern->Release(); }
            rawPattern->Release();
        }
    }
}
