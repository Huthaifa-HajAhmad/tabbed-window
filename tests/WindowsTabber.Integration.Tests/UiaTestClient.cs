using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Accessibility;

namespace WindowsTabber.Integration.Tests;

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

    private static bool TryInvokeOverflowViaNavigation(IUIAutomationElement* root, IUIAutomation* uia)
    {
        IUIAutomationTreeWalker* walker = uia->RawViewWalker;
        if (walker is null) { return false; }
        IUIAutomationElement* last = null;
        try
        {
            last = walker->GetLastChildElement(root);
            if (last is null) { return false; }
            string autoId = ReadBstr(last->CurrentAutomationId);
            if (autoId != "TabStripOverflowButton") { return false; }
            return TryInvoke(last);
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
