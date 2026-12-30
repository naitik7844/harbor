using System.Runtime.InteropServices;

namespace Harbor.App.Interop;

// The desktop's live icon view is exposed by the shell's IFolderView (implemented by Explorer's
// desktop IShellView). These documented shell interfaces let Harbor read the icon list and move
// icons between grid cells without touching files or sending input to the desktop listview.

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("CDE725B0-CCC9-4519-917E-325D72FAB4CE")]
internal interface IFolderView
{
    [PreserveSig]
    int GetCurrentViewMode(out uint viewMode);

    [PreserveSig]
    int SetCurrentViewMode(uint viewMode);

    [PreserveSig]
    int GetFolder(ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? folder);

    [PreserveSig]
    int Item(int itemIndex, out nint pidl);

    [PreserveSig]
    int ItemCount(uint flags, out int count);

    [PreserveSig]
    int Items(uint flags, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? items);

    [PreserveSig]
    int GetSelectionMarkedItem(out int itemIndex);

    [PreserveSig]
    int GetFocusedItem(out int itemIndex);

    [PreserveSig]
    int GetItemPosition(nint pidl, out POINT position);

    [PreserveSig]
    int GetSpacing(out POINT spacing);

    [PreserveSig]
    int GetDefaultSpacing(out POINT spacing);

    [PreserveSig]
    int GetAutoArrange();

    [PreserveSig]
    int SelectItem(int itemIndex, uint flags);

    [PreserveSig]
    int SelectAndPositionItems(
        uint count,
        [MarshalAs(UnmanagedType.LPArray)] nint[] pidls,
        [MarshalAs(UnmanagedType.LPArray)] POINT[] points,
        uint flags);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("000214F2-0000-0000-C000-000000000046")]
internal interface IEnumIDList
{
    [PreserveSig]
    int Next(uint count, out nint pidl, out uint fetched);

    [PreserveSig]
    int Skip(uint count);

    [PreserveSig]
    int Reset();

    [PreserveSig]
    int Clone(out IEnumIDList? clone);
}

internal static class DesktopIconNative
{
    public const uint SvgioAllView = 2;
    public const uint SvsiPositionItem = 0x0080;

    /// <summary>Fully parsed name ("C:\...\file.txt" or "::{GUID}").</summary>
    public const uint SigdnDesktopAbsoluteParsing = 0x80028000;

    /// <summary>Friendly display name shown under the icon.</summary>
    public const uint SigdnNormalDisplay = 0x00000000;

    [DllImport("shell32.dll")]
    public static extern nint ILClone(nint pidl);

    [DllImport("shell32.dll")]
    public static extern void ILFree(nint pidl);

    [DllImport("shell32.dll")]
    public static extern int SHGetNameFromIDList(
        nint pidl,
        uint sigdnName,
        [MarshalAs(UnmanagedType.LPWStr)] out string? name);
}
