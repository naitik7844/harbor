using System.IO;
using System.Text;
using System.Text.Json;
using Harbor.App.Interop;
using Microsoft.Win32;

namespace Harbor.App.Services;

/// <summary>
/// Removes the native Windows taskbar from view while Harbor runs, without terminating or
/// patching Explorer. When the "macOS Desktop Mode" option is on (default):
///
/// 1. The taskbar is moved to the bottom edge and put in auto-hide (registry StuckRects3 /
///    TaskbarLocation + ABM_SETSTATE), so Explorer starts the same way after a restart or
///    sign-in and the bottom edge is not reserved in the work area.
/// 2. The taskbar window itself (Shell_TrayWnd, plus any Shell_SecondaryTrayWnd) is hidden with
///    ShowWindow(SW_HIDE), so it does not even slide up when the pointer touches the bottom edge.
///    A lightweight watchdog re-hides it if the shell shows it again.
///
/// The taskbar's previous edge, auto-hide state and StuckRects bytes are backed up once to
/// %APPDATA%\Harbor\taskbar-backup.json. The taskbar is shown again and restored to that backup
/// when Harbor exits or the option is turned off; the backup is then removed.
/// </summary>
public sealed class TaskbarService : IDisposable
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
    private readonly object _gate = new();
    private TaskbarBackup? _backup;
    private Timer? _watchdog;
    private volatile bool _applied;
    private volatile bool _disposed;

    public TaskbarService(string? directory = null)
    {
        var folder = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Harbor");
        _backupPath = Path.Combine(folder, "taskbar-backup.json");
    }

    /// <summary>True while Harbor keeps the taskbar hidden.</summary>
    public bool Applied => _applied;

    /// <summary>
    /// Hide the native taskbar: move it to the bottom edge, auto-hide it (so the work area keeps
    /// the full bottom of the screen) and hide its window. The first call records the user's
    /// original taskbar state; later calls keep that original backup.
    /// </summary>
    public bool Apply()
    {
        try
        {
            lock (_gate)
            {
                _backup ??= LoadBackup() ?? CaptureBackup();
                SaveBackup(_backup);
            }

            if (ReadLocation() is int location && location != BottomLocation)
            {
                using var advanced = Registry.CurrentUser.OpenSubKey(AdvancedKey, writable: true);
                advanced?.SetValue(LocationValue, BottomLocation, RegistryValueKind.DWord);
            }

            // StuckRects3 is what Explorer reads at sign-in / after a restart; ABM_SETSTATE applies
            // the same state to the running taskbar immediately.
            WriteStuckRects(autoHide: true, edge: BottomEdge);
            AppBarNative.SetTaskbarState(AppBarNative.ABS_AUTOHIDE);

            lock (_gate)
            {
                _applied = true;
                HideTaskbarWindows();
                _watchdog ??= new Timer(_ => OnWatchdog(), null, 800, 800);
            }

            Log.Info("Native taskbar hidden at the bottom edge.");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not hide the Windows taskbar", ex);
            return false;
        }
    }

    /// <summary>Show the taskbar again and put it back exactly as it was before Harbor hid it.</summary>
    public void Restore()
    {
        // Hold the watchdog lock for the whole restore so an in-flight tick can never hide the
        // taskbar again after it is shown below, and so concurrent callers (exit, session end,
        // process-exit fallback) cannot interleave their registry and window changes.
        lock (_gate)
        {
            var backup = _backup ?? LoadBackup();
            if (backup is null && !_applied)
            {
                return;
            }

            try
            {
                _applied = false;
                _watchdog?.Dispose();
                _watchdog = null;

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
                ShowTaskbarWindows();
                _backup = null;
                TryDeleteBackup();
                Log.Info("Native taskbar restored to its original position.");
            }
            catch (Exception ex)
            {
                // Keep the backup both in memory and on disk so a later recovery attempt can retry.
                Log.Warn("Could not restore the Windows taskbar", ex);
            }
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        lock (_gate)
        {
            _watchdog?.Dispose();
            _watchdog = null;
        }

        GC.SuppressFinalize(this);
    }

    private void OnWatchdog()
    {
        if (_disposed)
        {
            return;
        }

        lock (_gate)
        {
            if (!_applied || _disposed)
            {
                return;
            }

            try
            {
                HideTaskbarWindows();
            }
            catch (Exception)
            {
                // Explorer may be between taskbar windows during a restart; the next tick retries.
            }
        }
    }

    private static void HideTaskbarWindows()
    {
        foreach (var hwnd in FindTaskbarWindows())
        {
            if (NativeMethods.IsWindowVisible(hwnd))
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
            }
        }
    }

    private static void ShowTaskbarWindows()
    {
        foreach (var hwnd in FindTaskbarWindows())
        {
            if (!NativeMethods.IsWindowVisible(hwnd))
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNOACTIVATE);
            }
        }
    }

    private static List<nint> FindTaskbarWindows()
    {
        var handles = new List<nint>();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            var className = new StringBuilder(64);
            NativeMethods.GetClassName(hwnd, className, className.Capacity);
            var name = className.ToString();
            if (name.Equals("Shell_TrayWnd", StringComparison.Ordinal)
                || name.Equals("Shell_SecondaryTrayWnd", StringComparison.Ordinal))
            {
                handles.Add(hwnd);
            }

            return true;
        }, nint.Zero);
        return handles;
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

            var backup = JsonSerializer.Deserialize<TaskbarBackup>(File.ReadAllText(_backupPath), JsonOptions);
            if (backup is null || !IsValidBackup(backup))
            {
                Log.Warn("Ignoring an unreadable taskbar backup");
                return null;
            }

            return backup;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not read the taskbar backup", ex);
            return null;
        }
    }

    private static bool IsValidBackup(TaskbarBackup backup)
    {
        if (backup.Location is < 0 or > BottomLocation || backup.Edge > BottomEdge)
        {
            return false;
        }

        if (backup.StuckRects is null)
        {
            return true;
        }

        if (backup.StuckRects.Length == 0)
        {
            return false;
        }

        try
        {
            return Convert.FromBase64String(backup.StuckRects).Length > EdgeIndex;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private void SaveBackup(TaskbarBackup backup)
    {
        // Write to a sibling temp file and swap it in atomically so a crash or power loss cannot
        // leave a truncated backup: without the original backup the user's taskbar setup would
        // not be recoverable.
        var folder = Path.GetDirectoryName(_backupPath)!;
        Directory.CreateDirectory(folder);
        var tempPath = _backupPath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(backup, JsonOptions));
        File.Move(tempPath, _backupPath, overwrite: true);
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
