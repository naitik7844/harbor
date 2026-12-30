using Harbor.App.Interop;
using Harbor.App.Services;

namespace Harbor.App.MenuBar;

/// <summary>Window commands shared by curated app menus (Minimize, Zoom, Close).</summary>
internal static class WindowCommands
{
    public static Action Minimize(nint hwnd) => () =>
    {
        if (hwnd != nint.Zero && NativeMethods.IsWindow(hwnd))
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_MINIMIZE);
        }
    };

    public static Action Zoom(nint hwnd) => () =>
    {
        if (hwnd != nint.Zero && NativeMethods.IsWindow(hwnd))
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.IsZoomed(hwnd) ? NativeMethods.SW_RESTORE : NativeMethods.SW_MAXIMIZE);
        }
    };

    public static Action Close(nint hwnd) => () =>
    {
        if (hwnd != nint.Zero && NativeMethods.IsWindow(hwnd))
        {
            NativeMethods.PostMessage(hwnd, NativeMethods.WM_CLOSE, nint.Zero, nint.Zero);
        }
    };

    public static BarMenuItem MinimizeItem(nint hwnd) => BarMenuItem.Command("Minimize", Minimize(hwnd));

    public static BarMenuItem ZoomItem(nint hwnd) => BarMenuItem.Command("Zoom", Zoom(hwnd));

    public static BarMenuItem CloseItem(nint hwnd) => BarMenuItem.Command("Close Window", Close(hwnd));

    /// <summary>Menu item that sends a keyboard shortcut to the foreground app.</summary>
    public static BarMenuItem Chord(string title, string chord, string shortcut) =>
        BarMenuItem.Command(title, () => KeyChord.Send(chord), shortcut);

    public static BarMenuItem AboutWindows() =>
        BarMenuItem.Command("About Windows", () => ShellLauncher.Launch(ShellLauncher.SystemTool("winver.exe"), null, null));
}
