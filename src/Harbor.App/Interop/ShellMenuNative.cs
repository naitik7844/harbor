using System.Reflection;
using System.Runtime.InteropServices;

namespace Harbor.App.Interop;

// The desktop background context menu is exposed by the shell's IShellView for the desktop
// folder. These are the documented shell COM interfaces (same vtable order as the Windows SDK),
// trimmed to the methods Harbor calls. They let the Desktop menu read the real shell menu and
// invoke its commands through IContextMenu, so nothing is guessed or faked.

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("000214E6-0000-0000-C000-000000000046")]
internal interface IShellFolder
{
    [PreserveSig]
    int ParseDisplayName(nint hwnd, nint pbc, [MarshalAs(UnmanagedType.LPWStr)] string name, out uint eaten, out nint pidl, out uint attrs);

    [PreserveSig]
    int EnumObjects(nint hwnd, uint flags, out nint enumIdList);

    [PreserveSig]
    int BindToObject(nint pidl, nint pbc, ref Guid riid, out nint ppv);

    [PreserveSig]
    int BindToStorage(nint pidl, nint pbc, ref Guid riid, out nint ppv);

    [PreserveSig]
    int CompareIDs(nint lParam, nint pidl1, nint pidl2);

    [PreserveSig]
    int CreateViewObject(nint hwndOwner, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppv);

    [PreserveSig]
    int GetAttributesOf(uint cidl, nint apidl, ref uint rgf);

    [PreserveSig]
    int GetUIObjectOf(nint hwndOwner, uint cidl, nint apidl, ref Guid riid, nint rgfReserved, out nint ppv);

    [PreserveSig]
    int GetDisplayNameOf(nint pidl, uint flags, nint name);

    [PreserveSig]
    int SetNameOf(nint hwnd, nint pidl, [MarshalAs(UnmanagedType.LPWStr)] string name, uint flags, out nint pidlOut);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("000214E3-0000-0000-C000-000000000046")]
internal interface IShellView
{
    [PreserveSig]
    int GetWindow(out nint hwnd);

    [PreserveSig]
    int ContextSensitiveHelp([MarshalAs(UnmanagedType.Bool)] bool enter);

    [PreserveSig]
    int TranslateAccelerator(nint msg);

    [PreserveSig]
    int EnableModeless([MarshalAs(UnmanagedType.Bool)] bool enable);

    [PreserveSig]
    int UIActivate(uint state);

    [PreserveSig]
    int Refresh();

    [PreserveSig]
    int CreateViewWindow(nint prev, nint fs, nint rc, out nint hwnd);

    [PreserveSig]
    int DestroyViewWindow();

    [PreserveSig]
    int GetCurrentInfo(nint fs);

    [PreserveSig]
    int AddPropertySheetPages(uint reserved, nint fn, nint lparam);

    [PreserveSig]
    int SaveViewState();

    [PreserveSig]
    int SelectItem(nint pidl, uint flags);

    [PreserveSig]
    int GetItemObject(uint item, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppv);
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("000214E4-0000-0000-C000-000000000046")]
internal interface IContextMenu
{
    [PreserveSig]
    int QueryContextMenu(nint hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);

    [PreserveSig]
    int InvokeCommand(nint pici);

    [PreserveSig]
    int GetCommandString(nint idCmd, uint type, nint reserved, nint name, uint cchMax);
}

/// <summary>Extends IContextMenu with the message hook that populates dynamic submenus (New, Send to).</summary>
[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("000214F4-0000-0000-C000-000000000046")]
internal interface IContextMenu2
{
    [PreserveSig]
    int QueryContextMenu(nint hmenu, uint indexMenu, uint idCmdFirst, uint idCmdLast, uint flags);

    [PreserveSig]
    int InvokeCommand(nint pici);

    [PreserveSig]
    int GetCommandString(nint idCmd, uint type, nint reserved, nint name, uint cchMax);

    [PreserveSig]
    int HandleMenuMsg(uint uMsg, nint wParam, nint lParam);
}

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
internal struct CMINVOKECOMMANDINFOEX
{
    public int cbSize;
    public uint fMask;
    public nint hwnd;
    public nint lpVerb;
    public nint lpParameters;
    public nint lpDirectory;
    public int nShow;
    public uint dwHotKey;
    public nint hIcon;
    public nint lpTitle;
    public nint lpVerbW;
    public nint lpParametersW;
    public nint lpDirectoryW;
    public nint lpTitleW;
    public POINT ptInvoke;
}

[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
internal interface IServiceProvider
{
    [PreserveSig]
    int QueryService(ref Guid guidService, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object? ppvObject);
}

/// <summary>The parts of IShellBrowser needed to reach the shell view a browser is showing.</summary>
[ComImport]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
[Guid("000214E2-0000-0000-C000-000000000046")]
internal interface IShellBrowser
{
    [PreserveSig]
    int GetWindow(out nint phwnd);

    [PreserveSig]
    int ContextSensitiveHelp([MarshalAs(UnmanagedType.Bool)] bool enter);

    [PreserveSig]
    int InsertMenusSB(nint hmenuShared, nint lpMenuWidths);

    [PreserveSig]
    int SetMenuSB(nint hmenuShared, nint holemenuRes, nint hwndActiveObject);

    [PreserveSig]
    int RemoveMenusSB(nint hmenuShared);

    [PreserveSig]
    int SetStatusTextSB(nint pszStatusText);

    [PreserveSig]
    int EnableModelessSB([MarshalAs(UnmanagedType.Bool)] bool enable);

    [PreserveSig]
    int TranslateAcceleratorSB(nint pmsg, ushort wID);

    [PreserveSig]
    int BrowseObject(nint pidl, uint wFlags);

    [PreserveSig]
    int GetViewStateStream(uint grfMode, out nint ppStrm);

    [PreserveSig]
    int GetControlWindow(uint id, out nint phwnd);

    [PreserveSig]
    int SendControlMsg(uint id, uint uMsg, nint wParam, nint lParam, out nint pret);

    [PreserveSig]
    int QueryActiveShellView([MarshalAs(UnmanagedType.Interface)] out IShellView? view);
}

/// <summary>P/Invokes and helpers for reading the desktop folder's real shell context menu.</summary>
internal static class ShellMenuNative
{
    public const uint WM_INITMENUPOPUP = 0x0117;
    public const uint SVGIO_BACKGROUND = 0;

    private const int SwcDesktop = 8;
    private const int SwfoNeedDispatch = 1;
    private static readonly Guid ShellWindowsClsid = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");
    private static readonly Guid TopLevelBrowserService = new("4C96BE40-915C-11CF-99D3-00AA004AE837");

    /// <summary>
    /// The IShellView Explorer is actually showing for the desktop. Its background menu carries
    /// the true view state (icon size, sort field, align-to-grid, shell and app verbs), unlike a
    /// freshly created detached view. Reached through the shell's documented ShellWindows
    /// automation object: FindWindowSW(CSIDL_DESKTOP, SWC_DESKTOP) → IServiceProvider →
    /// SID_STopLevelBrowser → IShellBrowser.QueryActiveShellView.
    /// </summary>
    public static bool TryGetDesktopShellView(out IShellView? view)
    {
        view = null;
        try
        {
            var shellWindowsType = Type.GetTypeFromCLSID(ShellWindowsClsid);
            if (shellWindowsType is null)
            {
                return false;
            }

            var shellWindows = Activator.CreateInstance(shellWindowsType);
            if (shellWindows is null)
            {
                return false;
            }

            // Late-bound because the ShellWindows coclass lives behind a dual IDispatch proxy;
            // FindWindowSW takes (CSIDL_DESKTOP, NULL, SWC_DESKTOP, hwnd, SWFO_NEEDDISPATCH) and
            // returns the desktop shell window's IDispatch.
            var args = new object?[] { 0, null, SwcDesktop, 0, SwfoNeedDispatch };
            var dispatch = shellWindowsType.InvokeMember(
                "FindWindowSW",
                BindingFlags.InvokeMethod,
                null,
                shellWindows,
                args);
            if (dispatch is not IServiceProvider provider)
            {
                return false;
            }

            var service = TopLevelBrowserService;
            var browserIid = typeof(IShellBrowser).GUID;
            if (provider.QueryService(ref service, ref browserIid, out var browserObject) < 0
                || browserObject is not IShellBrowser browser)
            {
                return false;
            }

            return browser.QueryActiveShellView(out view) >= 0 && view is not null;
        }
        catch (Exception)
        {
            view = null;
            return false;
        }
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetDesktopFolder([MarshalAs(UnmanagedType.Interface)] out IShellFolder? folder);

    [DllImport("user32.dll")]
    public static extern nint CreatePopupMenu();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DestroyMenu(nint hMenu);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowW(string? className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowExW(nint parent, nint after, string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    public static int GetDesktopFolder(out IShellFolder? folder) => SHGetDesktopFolder(out folder);

    /// <summary>
    /// The desktop view window Explorer owns. It is used as the owner window when creating the
    /// desktop IShellView and as the parent for commands that open UI.
    /// </summary>
    public static nint GetDesktopViewWindow()
    {
        var progman = FindWindowW("Progman", null);
        var defView = progman != nint.Zero ? FindWindowExW(progman, nint.Zero, "SHELLDLL_DefView", null) : nint.Zero;
        if (defView != nint.Zero)
        {
            return defView;
        }

        // When the desktop wallpaper is hosted through WorkerW, SHELLDLL_DefView lives there.
        var worker = nint.Zero;
        while ((worker = FindWindowExW(nint.Zero, worker, "WorkerW", null)) != nint.Zero)
        {
            defView = FindWindowExW(worker, nint.Zero, "SHELLDLL_DefView", null);
            if (defView != nint.Zero)
            {
                return defView;
            }
        }

        return GetShellWindow();
    }
}
