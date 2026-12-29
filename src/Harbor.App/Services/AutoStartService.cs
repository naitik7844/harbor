using System.IO;
using Harbor.Core;
using Microsoft.Win32;

namespace Harbor.App.Services;

/// <summary>
/// Keeps HKCU\Software\Microsoft\Windows\CurrentVersion\Run\Harbor in sync with the
/// "Start with Windows" setting. Per-user only; never needs elevation.
/// </summary>
public static class AutoStartService
{
    public static string CurrentExecutablePath
    {
        get
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(path))
            {
                return path;
            }

            // Fallback for hosts where ProcessPath is unavailable (single-file publishes always
            // provide ProcessPath; Assembly.Location would be empty there).
            var baseDirectory = AppContext.BaseDirectory;
            return string.IsNullOrWhiteSpace(baseDirectory) ? "" : Path.Combine(baseDirectory, "Harbor.exe");
        }
    }

    /// <summary>The command currently registered for Harbor, or null when absent.</summary>
    public static string? Read()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupCommand.RunKeyPath, writable: false);
            return key?.GetValue(StartupCommand.ValueName) as string;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not read the Start with Windows registry value", ex);
            return null;
        }
    }

    /// <summary>
    /// Make the Run value match the setting and executable. Returns false when the registry could
    /// not be updated (the caller only logs this; it never blocks startup).
    /// </summary>
    public static bool Sync(bool enabled, string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return false;
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(StartupCommand.RunKeyPath, writable: true)
                ?? Registry.CurrentUser.CreateSubKey(StartupCommand.RunKeyPath, writable: true);
            if (key is null)
            {
                return false;
            }

            var existing = key.GetValue(StartupCommand.ValueName) as string;
            if (!enabled)
            {
                if (existing is not null)
                {
                    key.DeleteValue(StartupCommand.ValueName, throwOnMissingValue: false);
                    Log.Info("Start with Windows disabled.");
                }

                return true;
            }

            if (StartupCommand.Matches(existing, executablePath))
            {
                return true;
            }

            var command = StartupCommand.Format(executablePath);
            key.SetValue(StartupCommand.ValueName, command, RegistryValueKind.String);
            Log.Info($"Start with Windows enabled: {command}");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not update the Start with Windows registry value", ex);
            return false;
        }
    }
}
