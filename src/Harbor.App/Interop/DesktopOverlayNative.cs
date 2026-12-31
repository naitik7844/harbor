using System.Runtime.InteropServices;

namespace Harbor.App.Interop;

/// <summary>
/// Finds Explorer's desktop icon list and lets Harbor temporarily hide that list while its own
/// macOS-style desktop icon layer is visible. Only the listview is hidden (the wallpaper and the
/// shell's desktop view stay intact), and it is shown again when Harbor exits.
/// </summary>
internal static class DesktopOverlayNative
{
    private const uint GaRoot = 2;
    private const int GwlHwndParent = -8;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowW(string? className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint FindWindowExW(nint parent, nint after, string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd, uint flags);

    /// <summary>The live SHELLDLL_DefView window (inside Progman or a WorkerW window).</summary>
    public static nint FindDesktopView()
    {
        var progman = FindWindowW("Progman", null);
        var defView = progman != nint.Zero
            ? FindWindowExW(progman, nint.Zero, "SHELLDLL_DefView", null)
            : nint.Zero;
        if (defView != nint.Zero)
        {
            return defView;
        }

        var worker = nint.Zero;
        while ((worker = FindWindowExW(nint.Zero, worker, "WorkerW", null)) != nint.Zero)
        {
            defView = FindWindowExW(worker, nint.Zero, "SHELLDLL_DefView", null);
            if (defView != nint.Zero)
            {
                return defView;
            }
        }

        return nint.Zero;
    }

    public static nint FindDesktopListView()
    {
        var defView = FindDesktopView();
        return defView != nint.Zero
            ? FindWindowExW(defView, nint.Zero, "SysListView32", null)
            : nint.Zero;
    }

    /// <summary>The top-level desktop window (Progman/WorkerW) used as the overlay's owner.</summary>
    public static nint GetDesktopRootWindow()
    {
        var defView = FindDesktopView();
        if (defView != nint.Zero)
        {
            var root = GetAncestor(defView, GaRoot);
            if (root != nint.Zero)
            {
                return root;
            }
        }

        return FindWindowW("Progman", null);
    }

    public static nint HideNativeIcons()
    {
        var listView = FindDesktopListView();
        if (listView != nint.Zero && NativeMethods.IsWindowVisible(listView))
        {
            NativeMethods.ShowWindow(listView, NativeMethods.SW_HIDE);
        }

        return listView;
    }

    public static void RestoreNativeIcons()
    {
        var listView = FindDesktopListView();
        if (listView != nint.Zero)
        {
            NativeMethods.ShowWindow(listView, NativeMethods.SW_SHOW);
        }
    }

    /// <summary>
    /// Keeps the WPF overlay out of Alt+Tab/taskbar and directly above the desktop window, so
    /// ordinary app windows always cover it while it stays over the wallpaper and native icons.
    /// </summary>
    public static void AttachToDesktop(nint hwnd)
    {
        if (hwnd == nint.Zero)
        {
            return;
        }

        var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        exStyle &= ~NativeMethods.WS_EX_APPWINDOW;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new nint(exStyle));

        var owner = GetDesktopRootWindow();
        if (owner == nint.Zero)
        {
            return;
        }

        if (NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER) != owner)
        {
            NativeMethods.SetWindowLongPtr(hwnd, GwlHwndParent, owner);
        }

        NativeMethods.SetWindowPos(
            hwnd,
            owner,
            0,
            0,
            0,
            0,
            SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
    }
}
