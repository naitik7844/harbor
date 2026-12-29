using System.Diagnostics;
using System.IO;
using Harbor.App.Interop;
using Harbor.Core;

namespace Harbor.App.Services;

internal static class ShellLauncher
{
    public static bool Launch(PinnedApp app) => Launch(app.TargetPath, app.Arguments, app.WorkingDirectory);

    public static bool Launch(AppEntry entry) => Launch(entry.TargetPath, entry.Arguments, entry.WorkingDirectory);

    /// <summary>
    /// Brings an existing window to the foreground. Windows blocks SetForegroundWindow from a
    /// background process, so attach to the foreground and target input threads first; fall back
    /// to SwitchToThisWindow if the foreground still did not change.
    /// </summary>
    public static bool BringToFront(nint hwnd)
    {
        if (hwnd == nint.Zero || !NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

        if (NativeMethods.IsIconic(hwnd))
        {
            NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
        }

        if (NativeMethods.GetForegroundWindow() == hwnd)
        {
            return true;
        }

        var currentThread = NativeMethods.GetCurrentThreadId();
        var foreground = NativeMethods.GetForegroundWindow();
        var foregroundThread = foreground != nint.Zero
            ? NativeMethods.GetWindowThreadProcessId(foreground, out _)
            : 0u;
        var targetThread = NativeMethods.GetWindowThreadProcessId(hwnd, out _);

        var attachedForeground = foregroundThread != 0 && foregroundThread != currentThread
            && NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);
        var attachedTarget = targetThread != 0 && targetThread != currentThread && targetThread != foregroundThread
            && NativeMethods.AttachThreadInput(currentThread, targetThread, true);
        try
        {
            NativeMethods.BringWindowToTop(hwnd);
            NativeMethods.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attachedTarget)
            {
                NativeMethods.AttachThreadInput(currentThread, targetThread, false);
            }

            if (attachedForeground)
            {
                NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
            }
        }

        if (NativeMethods.GetForegroundWindow() != hwnd)
        {
            NativeMethods.SwitchToThisWindow(hwnd, true);
        }

        return NativeMethods.GetForegroundWindow() == hwnd;
    }

    public static bool Launch(string target, string? arguments, string? workingDirectory)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return false;
        }

        try
        {
            var info = new ProcessStartInfo
            {
                FileName = Environment.ExpandEnvironmentVariables(target.Trim().Trim('"')),
                Arguments = arguments ?? "",
                UseShellExecute = true,
            };

            if (!string.IsNullOrWhiteSpace(workingDirectory) && Directory.Exists(workingDirectory))
            {
                info.WorkingDirectory = workingDirectory;
            }

            Process.Start(info);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not launch '{target}'", ex);
            return false;
        }
    }
}
