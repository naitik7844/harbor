using System.Runtime.InteropServices;
using System.Text;

namespace Harbor.App.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct MENUITEMINFOW
{
    public int cbSize;
    public uint fMask;
    public uint fType;
    public uint fState;
    public uint wID;
    public nint hSubMenu;
    public nint hbmpChecked;
    public nint hbmpUnchecked;
    public nint dwItemData;
    public nint dwTypeData;
    public uint cch;
    public nint hbmpItem;
}

/// <summary>Reads classic Win32 HMENU trees so live menus can be shown in Harbor's own dropdowns.</summary>
internal static class MenuNative
{
    public const uint MIIM_STATE = 0x00000001;
    public const uint MIIM_ID = 0x00000002;
    public const uint MIIM_SUBMENU = 0x00000004;
    public const uint MIIM_STRING = 0x00000040;
    public const uint MIIM_FTYPE = 0x00000100;

    public const uint MFT_SEPARATOR = 0x00000800;
    public const uint MFT_OWNERDRAW = 0x00000100;
    public const uint MFT_MENUBREAK = 0x00000040;
    public const uint MFT_MENUBARBREAK = 0x00000020;

    public const uint MFS_CHECKED = 0x00000008;
    public const uint MFS_GRAYED = 0x00000003;

    public const int MF_BYPOSITION = 0x00000400;
    public const int MF_BYCOMMAND = 0x00000000;
    public const uint MF_GRAYED = 0x00000001;

    public const uint WM_COMMAND = 0x0111;

    [DllImport("user32.dll")]
    public static extern nint GetMenu(nint hWnd);

    [DllImport("user32.dll")]
    public static extern nint GetSubMenu(nint hMenu, int nPos);

    [DllImport("user32.dll")]
    public static extern int GetMenuItemCount(nint hMenu);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetMenuItemInfoW(nint hMenu, uint uItem, [MarshalAs(UnmanagedType.Bool)] bool fByPosition, ref MENUITEMINFOW lpmii);

    [DllImport("user32.dll")]
    public static extern uint GetMenuState(nint hMenu, uint uId, uint uFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetMenuStringW(nint hMenu, uint uIDItem, StringBuilder lpString, int cchMax, uint uFlag);

    public static string GetMenuString(nint hMenu, int position)
    {
        var buffer = new StringBuilder(256);
        var length = GetMenuStringW(hMenu, (uint)position, buffer, buffer.Capacity, MF_BYPOSITION);
        return length > 0 ? buffer.ToString() : "";
    }

    /// <summary>Invoke a classic menu command exactly as the app's own menu would.</summary>
    public static bool PostCommand(nint hwnd, uint commandId)
        => hwnd != nint.Zero && commandId != 0 && NativeMethods.PostMessage(hwnd, WM_COMMAND, (nint)commandId, nint.Zero);
}
