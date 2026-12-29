using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace WindowsTabber.Strip;

[StructLayout(LayoutKind.Sequential)]
internal struct UiaRect
{
    public double Left;
    public double Top;
    public double Width;
    public double Height;
}

/// <summary>
/// Minimal layout matching native Win32 VARIANT on x64 (24 bytes) for UI Automation properties.
/// </summary>
[StructLayout(LayoutKind.Explicit, Size = 24)]
internal struct UiaVariant
{
    [FieldOffset(0)] public ushort Vt;
    [FieldOffset(8)] public int IntValue;
    [FieldOffset(8)] public short BoolValue;
    [FieldOffset(8)] public nint PtrValue;

    public const ushort VtEmpty = 0;
    public const ushort VtI4 = 3;
    public const ushort VtBstr = 8;
    public const ushort VtBool = 11;

    public static UiaVariant Empty => default;

    public static UiaVariant FromInt(int value) => new() { Vt = VtI4, IntValue = value };

    public static UiaVariant FromBool(bool value) => new() { Vt = VtBool, BoolValue = (short)(value ? -1 : 0) };

    public static UiaVariant FromString(string value) =>
        new() { Vt = VtBstr, PtrValue = Marshal.StringToBSTR(value) };
}

internal static unsafe class UiaNativeMethods
{
    public const int UiaAppendRuntimeId = 3;
    private const ushort VtI4 = 3;

    [DllImport("oleaut32.dll", ExactSpelling = true)]
    public static extern nint SafeArrayCreateVector(ushort vt, int lowerBound, uint elementCount);

    [DllImport("oleaut32.dll", ExactSpelling = true)]
    public static extern int SafeArrayPutElement(nint psa, int* indices, void* value);

    [DllImport("oleaut32.dll", ExactSpelling = true)]
    public static extern int SafeArrayDestroy(nint psa);

    [DllImport("uiautomationcore.dll", ExactSpelling = true)]
    public static extern int UiaRaiseNotificationEvent(
        nint provider,
        int notificationKind,
        int notificationProcessing,
        nint displayStringBstr,
        nint activityIdBstr);

    public static void RaiseActionNotice(nint providerSimplePtr, string message)
    {
        if (providerSimplePtr == 0 || string.IsNullOrWhiteSpace(message)) { return; }
        nint textBstr = Marshal.StringToBSTR(message);
        nint activityBstr = Marshal.StringToBSTR("WindowsTabber.StripNotice");
        try
        {
            // NotificationKind_ActionCompleted = 2, NotificationProcessing_MostRecent = 3
            _ = UiaRaiseNotificationEvent(providerSimplePtr, 2, 3, textBstr, activityBstr);
        }
        finally
        {
            Marshal.FreeBSTR(activityBstr);
            Marshal.FreeBSTR(textBstr);
        }
    }

    public static nint CreateRuntimeIdSafeArray(int itemId, int subId)
    {
        nint psa = SafeArrayCreateVector(VtI4, 0, 3);
        if (psa == 0)
        {
            return 0;
        }

        int[] values = [UiaAppendRuntimeId, itemId, subId];
        for (int i = 0; i < values.Length; i++)
        {
            int index = i;
            int val = values[i];
            if (SafeArrayPutElement(psa, &index, &val) < 0)
            {
                _ = SafeArrayDestroy(psa);
                return 0;
            }
        }

        return psa;
    }
}

[GeneratedComInterface]
[Guid("d6dd68d1-86fd-4332-8666-9abedea2d24c")]
internal unsafe partial interface IUiaRawElementProviderSimple
{
    [PreserveSig] int GetProviderOptions(int* pRetVal);
    [PreserveSig] int GetPatternProvider(int patternId, nint* pRetVal);
    [PreserveSig] int GetPropertyValue(int propertyId, UiaVariant* pRetVal);
    [PreserveSig] int GetHostRawElementProvider(nint* pRetVal);
}

[GeneratedComInterface]
[Guid("f7063da8-8359-439c-9297-bbc5299a7d87")]
internal unsafe partial interface IUiaRawElementProviderFragment
{
    [PreserveSig] int Navigate(int direction, nint* pRetVal);
    [PreserveSig] int GetRuntimeId(nint* pRetVal);
    [PreserveSig] int GetBoundingRectangle(UiaRect* pRetVal);
    [PreserveSig] int GetEmbeddedFragmentRoots(nint* pRetVal);
    [PreserveSig] int SetFocus();
    [PreserveSig] int GetFragmentRoot(nint* pRetVal);
}

[GeneratedComInterface]
[Guid("620ce2a5-ab8f-40a9-86cb-de3c75599b58")]
internal unsafe partial interface IUiaRawElementProviderFragmentRoot
{
    [PreserveSig] int ElementProviderFromPoint(double x, double y, nint* pRetVal);
    [PreserveSig] int GetFocus(nint* pRetVal);
}

[GeneratedComInterface]
[Guid("2acad808-b2d4-452d-a407-91ff1ad167b2")]
internal unsafe partial interface IUiaSelectionItemProvider
{
    [PreserveSig] int Select();
    [PreserveSig] int AddToSelection();
    [PreserveSig] int RemoveFromSelection();
    [PreserveSig] int GetIsSelected(int* pRetVal);
    [PreserveSig] int GetSelectionContainer(nint* pRetVal);
}

[GeneratedComInterface]
[Guid("54fcb24b-e18e-47a2-b4d3-eccbe77599a2")]
internal partial interface IUiaInvokeProvider
{
    [PreserveSig] int Invoke();
}
