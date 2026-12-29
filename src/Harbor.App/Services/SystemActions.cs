using System.Runtime.InteropServices;

namespace Harbor.App.Services;

/// <summary>Real session and power actions behind the Harbor orb menu.</summary>
internal static class SystemActions
{
    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetSuspendState([MarshalAs(UnmanagedType.Bool)] bool hibernate, [MarshalAs(UnmanagedType.Bool)] bool forceCritical, [MarshalAs(UnmanagedType.Bool)] bool disableWakeEvent);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();

    public static bool Sleep() => SetSuspendState(false, false, false);

    public static bool LockScreen() => LockWorkStation();

    public static bool Restart() => ShellLauncher.Launch("shutdown.exe", "/r /t 0", null);

    public static bool ShutDown() => ShellLauncher.Launch("shutdown.exe", "/s /t 0", null);

    public static bool SignOut() => ShellLauncher.Launch("shutdown.exe", "/l", null);
}
