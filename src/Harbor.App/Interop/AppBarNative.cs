using System.Runtime.InteropServices;

namespace Harbor.App.Interop;

/// <summary>
/// Thin wrapper over the shell's documented AppBar API (SHAppBarMessage). Harbor uses it for two
/// things: reserving the top strip of the screen for its menu bar (so the work area, maximized
/// windows, the desktop icons and the Launchpad all start below the bar) and asking the native
/// taskbar to apply auto-hide.
/// </summary>
internal static class AppBarNative
{
    public const uint ABM_NEW = 0x00000000;
    public const uint ABM_REMOVE = 0x00000001;
    public const uint ABM_QUERYPOS = 0x00000002;
    public const uint ABM_SETPOS = 0x00000003;
    public const uint ABM_SETSTATE = 0x0000000A;

    public const uint ABE_LEFT = 0;
    public const uint ABE_TOP = 1;
    public const uint ABE_RIGHT = 2;
    public const uint ABE_BOTTOM = 3;

    public const uint ABN_POSCHANGED = 0x00000001;
    public const uint ABN_FULLSCREENAPP = 0x00000002;

    public const uint ABS_AUTOHIDE = 0x00000001;
    public const uint ABS_ALWAYSONTOP = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    public struct APPBARDATA
    {
        public int cbSize;
        public nint hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public nint lParam;
    }

    [DllImport("shell32.dll")]
    private static extern nuint SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

    /// <summary>Ask the shell to apply a taskbar state: ABS_AUTOHIDE or ABS_ALWAYSONTOP.</summary>
    public static bool SetTaskbarState(uint state)
    {
        var data = new APPBARDATA
        {
            cbSize = Marshal.SizeOf<APPBARDATA>(),
            lParam = (nint)state,
        };
        return SHAppBarMessage(ABM_SETSTATE, ref data) != 0;
    }

    internal static nuint Send(uint message, ref APPBARDATA data) => SHAppBarMessage(message, ref data);
}

/// <summary>
/// Registers the menu bar window as an AppBar and reserves the top band of the primary monitor.
/// The shell keeps the band reserved (work area) until <see cref="Remove"/> is called; if Explorer
/// restarts, <see cref="Reset"/> makes the next call register again.
/// </summary>
internal sealed class AppBarRegistration
{
    private readonly nint _hwnd;
    private readonly uint _callbackMessage;
    private bool _registered;

    public AppBarRegistration(nint hwnd, uint callbackMessage)
    {
        _hwnd = hwnd;
        _callbackMessage = callbackMessage;
    }

    public bool IsRegistered => _registered;

    /// <summary>The band last granted by the shell, in physical pixels.</summary>
    public RECT Band { get; private set; }

    /// <summary>Register the window with the shell (ABM_NEW). Safe to call repeatedly.</summary>
    public bool Register()
    {
        if (_registered || _hwnd == nint.Zero)
        {
            return _registered;
        }

        var data = NewData();
        _registered = AppBarNative.Send(AppBarNative.ABM_NEW, ref data) != 0;
        return _registered;
    }

    /// <summary>Forget the registration, e.g. after Explorer restarted and the shell forgot its appbars.</summary>
    public void Reset() => _registered = false;

    /// <summary>
    /// Ask the shell where a top band of <paramref name="heightPx"/> fits at the top of the
    /// monitor, then reserve it. A visible top-docked taskbar or another AppBar can push the band
    /// down; the returned rectangle is the band that was actually reserved.
    /// </summary>
    public RECT ReserveTopBand(int left, int top, int right, int heightPx)
        => ReserveBand(AppBarNative.ABE_TOP, new RECT { Left = left, Top = top, Right = right, Bottom = top + heightPx }, heightPx);

    /// <summary>
    /// Reserves <paramref name="thicknessPx"/> pixels along one monitor edge. The proposed
    /// rectangle is the desired strip before the shell negotiates it against the taskbar and
    /// other AppBars; the returned rectangle is the band that was actually granted.
    /// </summary>
    public RECT ReserveBand(uint edge, RECT proposed, int thicknessPx)
    {
        if (thicknessPx <= 0)
        {
            Remove();
            return proposed;
        }

        if (!Register())
        {
            // The shell refused the registration: still report the desired strip so the owner
            // stays at the screen edge, just without a reserved work area.
            Band = proposed;
            return Band;
        }

        var data = NewData();
        data.uEdge = edge;
        data.rc = proposed;

        // QUERYPOS negotiates the position against the taskbar and other AppBars; SETPOS commits
        // it and is what moves the work area. The shell may move the inner edge, never the size.
        AppBarNative.Send(AppBarNative.ABM_QUERYPOS, ref data);
        switch (edge)
        {
            case AppBarNative.ABE_TOP:
                data.rc.Bottom = data.rc.Top + thicknessPx;
                break;
            case AppBarNative.ABE_BOTTOM:
                data.rc.Top = data.rc.Bottom - thicknessPx;
                break;
            case AppBarNative.ABE_LEFT:
                data.rc.Right = data.rc.Left + thicknessPx;
                break;
            case AppBarNative.ABE_RIGHT:
                data.rc.Left = data.rc.Right - thicknessPx;
                break;
        }

        if (data.rc.Right <= data.rc.Left || data.rc.Bottom <= data.rc.Top)
        {
            data.rc = proposed;
        }

        AppBarNative.Send(AppBarNative.ABM_SETPOS, ref data);
        Band = data.rc;
        return Band;
    }

    public void Remove()
    {
        if (!_registered)
        {
            return;
        }

        _registered = false;
        var data = NewData();
        AppBarNative.Send(AppBarNative.ABM_REMOVE, ref data);
    }

    private AppBarNative.APPBARDATA NewData() => new()
    {
        cbSize = Marshal.SizeOf<AppBarNative.APPBARDATA>(),
        hWnd = _hwnd,
        uCallbackMessage = _callbackMessage,
    };
}
