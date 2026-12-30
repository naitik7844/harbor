using System.Runtime.InteropServices;
using System.Text;

namespace Harbor.App.Interop;

[StructLayout(LayoutKind.Sequential)]
internal struct SYSTEM_POWER_STATUS
{
    public byte ACLineStatus;
    public byte BatteryFlag;
    public byte BatteryLifePercent;
    public byte SystemStatusFlag;
    public uint BatteryLifeTime;
    public uint BatteryFullLifeTime;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GUITHREADINFO
{
    public int cbSize;
    public uint flags;
    public nint hwndActive;
    public nint hwndFocus;
    public nint hwndCapture;
    public nint hwndMenuOwner;
    public nint hwndMoveSize;
    public nint hwndCaret;
    public RECT rcCaret;
}

/// <summary>Win32 entry points behind the top bar's system indicators.</summary>
internal static class SystemNative
{
    public const uint WM_INPUTLANGCHANGEREQUEST = 0x0050;
    // Use the three-letter ISO 639-2 code ("eng", "deu", ...) so the indicator matches the
    // Windows tray's "ENG IN" style rather than the two-letter ISO 639-1 ("en").
    public const uint LOCALE_SISO639LANGNAME = 0x00000067;
    public const uint LOCALE_SISO3166CTRYNAME = 0x0000005A;

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO pgui);

    [DllImport("user32.dll")]
    public static extern nint GetKeyboardLayout(uint idThread);

    [DllImport("user32.dll")]
    public static extern int GetKeyboardLayoutList(int nBuff, [Out] nint[]? lpList);

    [DllImport("kernel32.dll", EntryPoint = "GetLocaleInfoW", CharSet = CharSet.Unicode)]
    private static extern int GetLocaleInfo(uint locale, uint lcType, [Out] StringBuilder lpLCData, int cchData);

    public static string GetLocaleString(uint lcid, uint lcType)
    {
        var buffer = new StringBuilder(32);
        var length = GetLocaleInfo(lcid, lcType, buffer, buffer.Capacity);
        return length > 0 ? buffer.ToString() : "";
    }
}
