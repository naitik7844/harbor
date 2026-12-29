using System.IO;
using System.Text.Json;
using Harbor.App.Interop;
using Microsoft.Win32;

namespace Harbor.App.Services;

/// <summary>
/// Integrates Harbor's menu bar with the native Windows taskbar. When the "Auto-hide Windows
/// Taskbar" option is on (default), the native taskbar is moved to the bottom edge and
/// auto-hidden so Harbor's bar is the only top bar; the pointer at the bottom edge (or the
/// Windows key) still reveals it, and nothing here terminates Explorer or touches shell files.
///
/// The taskbar's previous edge, auto-hide state and StuckRects bytes are backed up once to
/// %APPDATA%\Harbor\taskbar-backup.json so the original setup is restored when Harbor exits or
/// the option is turned off — even if Harbor is restarted while the taskbar is still hidden.
/// </summary>
public sealed class TaskbarService
{
    private const string AdvancedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string StuckRectsKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StuckRects3";
    private const string LocationValue = "TaskbarLocation";
    private const string SettingsValue = "Settings";

    // Windows 11 26H2 "TaskbarLocation": 0 = left, 1 = top, 2 = right, 3 = bottom.
    private const int BottomLocation = 3;

    // StuckRects3 Settings layout (classic shell): [8] 2 = always on top, 3 = auto-hide;
    // [12] edge 0 = left, 1 = top, 2 = right, 3 = bottom.
    private const int AutoHideIndex = 8;
    private const int EdgeIndex = 12;
    private const byte AutoHideOn = 3;
    private const byte AutoHideOff = 2;
    private const byte BottomEdge = 3;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _backupPath;
    private TaskbarBackup? _backup;
    private bool _applied;

    public TaskbarService(string? directory = null)
    {
        var folder = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Harbor");
        _backupPath = Path.Combine(folder, "taskbar-backup.json");
    }

    /// <summary>True while Harbor has the taskbar hidden at the bottom.</summary>
    public bool Applied => _applied;

    /// <summary>
    /// Move the native taskbar to the bottom edge and auto-hide it. The first call records the
    /// user's original taskbar state; later calls keep that original backup.
    /// </summary>
    public bool Apply()
    {
        try
        {
            _backup ??= LoadBackup() ?? CaptureBackup();
            SaveBackup(_backup);

            if (ReadLocation() is int location && location != BottomLocation)
            {
                using var advanced = Registry.CurrentUser.OpenSubKey(AdvancedKey, writable: true);
                advanced?.SetValue(LocationValue, BottomLocation, RegistryValueKind.DWord);
            }

            // StuckRects3 is what Explorer reads at sign-in / after a restart; ABM_SETSTATE applies
            // the same state to the running taskbar immediately.
            WriteStuckRects(autoHide: true, edge: BottomEdge);
            AppBarNative.SetTaskbarState(AppBarNative.ABS_AUTOHIDE);
            _applied = true;
            Log.Info("Native taskbar moved to the bottom and auto-hidden.");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not auto-hide the Windows taskbar", ex);
            return false;
        }
    }

    /// <summary>Put the taskbar back exactly as it was before Harbor first hid it.</summary>
    public void Restore()
    {
        var backup = _backup ?? LoadBackup();
        if (backup is null && !_applied)
        {
            return;
        }

        try
        {
            using (var advanced = Registry.CurrentUser.OpenSubKey(AdvancedKey, writable: true))
            {
                if (advanced is not null)
                {
                    if (backup?.HadLocation == true)
                    {
                        advanced.SetValue(LocationValue, backup.Location, RegistryValueKind.DWord);
                    }
                    else if (backup is not null)
                    {
                        advanced.DeleteValue(LocationValue, throwOnMissingValue: false);
                    }
                }
            }

            var restored = backup is not null && RestoreStuckRects(backup);
            if (!restored)
            {
                WriteStuckRects(autoHide: backup?.AutoHide ?? false, edge: backup?.Edge ?? 1);
            }

            var autoHide = backup?.AutoHide ?? false;
            AppBarNative.SetTaskbarState(autoHide ? AppBarNative.ABS_AUTOHIDE : AppBarNative.ABS_ALWAYSONTOP);
            _applied = false;
            _backup = null;
            TryDeleteBackup();
            Log.Info("Native taskbar restored to its original position.");
        }
        catch (Exception ex)
        {
            Log.Warn("Could not restore the Windows taskbar", ex);
        }
    }

    private static int? ReadLocation()
    {
        using var advanced = Registry.CurrentUser.OpenSubKey(AdvancedKey);
        return advanced?.GetValue(LocationValue) is int value ? value : null;
    }

    private TaskbarBackup CaptureBackup()
    {
        var settings = ReadStuckRects();
        int? location = ReadLocation();
        return new TaskbarBackup
        {
            HadLocation = location.HasValue,
            Location = location ?? 0,
            StuckRects = settings is not null ? Convert.ToBase64String(settings) : null,
            AutoHide = settings is { Length: > AutoHideIndex } && settings[AutoHideIndex] == AutoHideOn,
            Edge = settings is { Length: > EdgeIndex } ? settings[EdgeIndex] : BottomEdge,
        };
    }

    private static byte[]? ReadStuckRects()
    {
        using var key = Registry.CurrentUser.OpenSubKey(StuckRectsKey);
        return key?.GetValue(SettingsValue) as byte[];
    }

    private static void WriteStuckRects(bool autoHide, byte edge)
    {
        var bytes = ReadStuckRects();
        if (bytes is null || bytes.Length <= EdgeIndex)
        {
            return;
        }

        bytes = (byte[])bytes.Clone();
        bytes[AutoHideIndex] = autoHide ? AutoHideOn : AutoHideOff;
        bytes[EdgeIndex] = edge;
        using var key = Registry.CurrentUser.OpenSubKey(StuckRectsKey, writable: true);
        key?.SetValue(SettingsValue, bytes, RegistryValueKind.Binary);
    }

    private static bool RestoreStuckRects(TaskbarBackup backup)
    {
        if (string.IsNullOrEmpty(backup.StuckRects))
        {
            return false;
        }

        var bytes = Convert.FromBase64String(backup.StuckRects);
        if (bytes.Length <= EdgeIndex)
        {
            return false;
        }

        using var key = Registry.CurrentUser.OpenSubKey(StuckRectsKey, writable: true);
        if (key is null)
        {
            return false;
        }

        key.SetValue(SettingsValue, bytes, RegistryValueKind.Binary);
        return true;
    }

    private TaskbarBackup? LoadBackup()
    {
        try
        {
            if (!File.Exists(_backupPath))
            {
                return null;
            }

            return JsonSerializer.Deserialize<TaskbarBackup>(File.ReadAllText(_backupPath), JsonOptions);
        }
        catch (Exception ex)
        {
            Log.Warn("Could not read the taskbar backup", ex);
            return null;
        }
    }

    private void SaveBackup(TaskbarBackup backup)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_backupPath)!);
        File.WriteAllText(_backupPath, JsonSerializer.Serialize(backup, JsonOptions));
    }

    private void TryDeleteBackup()
    {
        try
        {
            if (File.Exists(_backupPath))
            {
                File.Delete(_backupPath);
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Could not remove the taskbar backup", ex);
        }
    }

    private sealed class TaskbarBackup
    {
        public bool HadLocation { get; set; }
        public int Location { get; set; }
        public string? StuckRects { get; set; }
        public bool AutoHide { get; set; }
        public byte Edge { get; set; }
    }
}
