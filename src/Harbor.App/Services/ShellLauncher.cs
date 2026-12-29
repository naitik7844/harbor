using System.Diagnostics;
using System.IO;
using Harbor.Core;

namespace Harbor.App.Services;

internal static class ShellLauncher
{
    public static bool Launch(PinnedApp app) => Launch(app.TargetPath, app.Arguments, app.WorkingDirectory);

    public static bool Launch(AppEntry entry) => Launch(entry.TargetPath, entry.Arguments, entry.WorkingDirectory);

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
