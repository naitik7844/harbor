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

    // Always resolve the built-in tool under System32; bare names would be looked up by the shell.
    public static bool Restart() => ShellLauncher.Launch(ShellLauncher.SystemTool("shutdown.exe"), "/r /t 0", null);

    public static bool ShutDown() => ShellLauncher.Launch(ShellLauncher.SystemTool("shutdown.exe"), "/s /t 0", null);

    public static bool SignOut() => ShellLauncher.Launch(ShellLauncher.SystemTool("shutdown.exe"), "/l", null);
}
