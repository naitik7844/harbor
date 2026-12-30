using System.IO;
using System.Text.Json;
using Harbor.Core;
using Microsoft.Win32;

namespace Harbor.App.Services;

/// <summary>
/// Remembers the user's original Windows light/dark appearance values the first time Harbor's
/// appearance switch writes them, and puts those originals back when Harbor exits or recovers
/// from a crash. The recorded original values are never overwritten by a later toggle.
/// </summary>
public sealed class AppearanceGuard
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsValue = "AppsUseLightTheme";
    private const string SystemValue = "SystemUsesLightTheme";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _backupPath;
    private readonly object _gate = new();
    private AppearanceBackup? _backup;

    public AppearanceGuard(string? directory = null)
    {
        var folder = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Harbor");
        _backupPath = Path.Combine(folder, "appearance-backup.json");
    }

    /// <summary>
    /// Switch both Windows appearance values, saving the original values first so they can be
    /// restored later. Returns false if the registry could not be updated (a partial first write
    /// is rolled back).
    /// </summary>
    public bool Toggle(bool light)
    {
        lock (_gate)
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey, writable: true);
                if (key is null)
                {
                    return false;
                }

                var currentApps = key.GetValue(AppsValue);
                var currentSystem = key.GetValue(SystemValue);
                var existing = _backup ?? LoadBackup();
                var wasPending = existing is not null;
                var backup = existing ?? new AppearanceBackup
                {
                    Version = 1,
                    HadApps = currentApps is int,
                    Apps = currentApps is int apps ? apps : 0,
                    HadSystem = currentSystem is int,
                    System = currentSystem is int system ? system : 0,
                };
                if (!wasPending && PreserveInvalidBackup())
                {
                    TryDeleteFile(_backupPath + ".tmp");
                }

                var previousAppliedApps = backup.AppliedApps;
                var previousAppliedSystem = backup.AppliedSystem;
                var target = light ? 1 : 0;
                backup.AppliedApps = target;
                backup.AppliedSystem = target;
                SaveBackup(backup);
                _backup = backup;

                try
                {
                    key.SetValue(AppsValue, target, RegistryValueKind.DWord);
                    key.SetValue(SystemValue, target, RegistryValueKind.DWord);
                }
                catch (Exception ex)
                {
                    // Roll back a partial change. If the registry is back to its pre-toggle values
                    // there is nothing for a first-time backup to restore, so remove it; otherwise
                    // keep a valid backup that records whichever value Harbor actually changed.
                    var rolledBackApps = TryRestoreRaw(key, AppsValue, currentApps);
                    var rolledBackSystem = TryRestoreRaw(key, SystemValue, currentSystem);
                    if (!wasPending && rolledBackApps && rolledBackSystem)
                    {
                        _backup = null;
                        TryDeleteFile(_backupPath);
                        TryDeleteFile(_backupPath + ".tmp");
                    }
                    else
                    {
                        backup.AppliedApps = AppliedAfterFailure(key, AppsValue, target, previousAppliedApps);
                        backup.AppliedSystem = AppliedAfterFailure(key, SystemValue, target, previousAppliedSystem);
                        SaveBackup(backup);
                    }

                    Log.Warn("Could not change the Windows appearance", ex);
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("Could not change the Windows appearance", ex);
                return false;
            }
        }
    }

    /// <summary>
    /// Restore the original appearance values if Harbor's recorded values are still the ones in
    /// effect. Values changed by the user (or by Windows Settings) in the meantime are left alone.
    /// Returns true when the registry was changed.
    /// </summary>
    public bool RestorePending()
    {
        lock (_gate)
        {
            var backup = _backup ?? LoadBackup();
            if (backup is null)
            {
                if (File.Exists(_backupPath) || File.Exists(_backupPath + ".tmp"))
                {
                    if (PreserveInvalidBackup())
                    {
                        TryDeleteFile(_backupPath + ".tmp");
                    }
                }

                _backup = null;
                return false;
            }

            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey, writable: true);
                if (key is null)
                {
                    return false;
                }

                var changed = RestoreValue(key, AppsValue, backup.HadApps, backup.Apps, backup.AppliedApps);
                changed |= RestoreValue(key, SystemValue, backup.HadSystem, backup.System, backup.AppliedSystem);

                _backup = null;
                TryDeleteFile(_backupPath);
                TryDeleteFile(_backupPath + ".tmp");
                if (changed)
                {
                    ThemeService.BroadcastThemeChanged();
                    Log.Info("Windows appearance restored to its original setting.");
                }

                return changed;
            }
            catch (Exception ex)
            {
                // Keep the backup so a later exit or recovery attempt can retry.
                Log.Warn("Could not restore Windows appearance", ex);
                return false;
            }
        }
    }

    public static bool RestorePendingDefault() => new AppearanceGuard().RestorePending();

    public static bool RecoveryPending()
    {
        var path = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Harbor",
            "appearance-backup.json");
        return File.Exists(path) || File.Exists(path + ".tmp");
    }

    private static bool RestoreValue(RegistryKey key, string name, bool had, int original, int? applied)
    {
        if (applied is not int target || key.GetValue(name) is not int current || current != target)
        {
            return false;
        }

        if (had)
        {
            key.SetValue(name, original, RegistryValueKind.DWord);
        }
        else
        {
            key.DeleteValue(name, throwOnMissingValue: false);
        }

        return true;
    }

    private static bool TryRestoreRaw(RegistryKey key, string name, object? previous)
    {
        try
        {
            if (previous is int value)
            {
                key.SetValue(name, value, RegistryValueKind.DWord);
                return key.GetValue(name) is int current && current == value;
            }

            if (previous is null)
            {
                key.DeleteValue(name, throwOnMissingValue: false);
                return key.GetValue(name) is null;
            }
        }
        catch (Exception)
        {
        }

        return false;
    }

    private static int AppliedAfterFailure(RegistryKey key, string name, int target, int? previousApplied)
    {
        // If Harbor's attempted target is still in the registry, record it so the original value
        // is restored later. Otherwise restore the previous pending value (a valid 0/1), or keep
        // the target as a harmless marker when this was the first toggle.
        if (key.GetValue(name) is int current && current == target)
        {
            return target;
        }

        return previousApplied ?? target;
    }

    private AppearanceBackup? LoadBackup()
    {
        var main = TryLoadBackup(_backupPath);
        if (main is not null)
        {
            TryDeleteFile(_backupPath + ".tmp");
            return main;
        }

        var tempPath = _backupPath + ".tmp";
        var temp = TryLoadBackup(tempPath);
        if (temp is null)
        {
            return null;
        }

        if (File.Exists(_backupPath) && !PreserveInvalidBackup())
        {
            Log.Warn("Could not archive the unreadable appearance backup; keeping the valid temporary file for recovery.");
            return temp;
        }

        try
        {
            File.Move(tempPath, _backupPath, overwrite: true);
            Log.Info("Recovered the appearance backup from its temporary file.");
        }
        catch (Exception ex)
        {
            Log.Warn("Could not promote the recovered appearance backup", ex);
        }

        return temp;
    }

    private static AppearanceBackup? TryLoadBackup(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var backup = JsonSerializer.Deserialize<AppearanceBackup>(File.ReadAllText(path), JsonOptions);
            if (backup is null || !backup.IsValid())
            {
                Log.Warn($"Ignoring an unreadable appearance backup: {Path.GetFileName(path)}");
                return null;
            }

            return backup;
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not read the appearance backup {Path.GetFileName(path)}", ex);
            return null;
        }
    }

    private bool PreserveInvalidBackup()
    {
        try
        {
            if (!File.Exists(_backupPath))
            {
                return true;
            }

            var corruptPath = BackupArchive.CorruptPath(_backupPath, DateTimeOffset.UtcNow);
            File.Move(_backupPath, corruptPath, overwrite: false);
            Log.Warn($"Preserved an unreadable appearance backup as {Path.GetFileName(corruptPath)}.");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not preserve the unreadable appearance backup", ex);
            return false;
        }
    }

    private void SaveBackup(AppearanceBackup backup)
    {
        AtomicFile.WriteAllText(_backupPath, JsonSerializer.Serialize(backup, JsonOptions));
    }

    private void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not remove {Path.GetFileName(path)}", ex);
        }
    }

    private sealed class AppearanceBackup
    {
        public int Version { get; set; }
        public bool HadApps { get; set; }
        public int Apps { get; set; }
        public bool HadSystem { get; set; }
        public int System { get; set; }
        public int? AppliedApps { get; set; }
        public int? AppliedSystem { get; set; }

        public bool IsValid()
            => Version == 1
                && AppliedApps is 0 or 1
                && AppliedSystem is 0 or 1
                && (!HadApps || Apps is 0 or 1)
                && (!HadSystem || System is 0 or 1);
    }
}
