using System.IO;
using System.Text;
using System.Text.Json;
using Harbor.App.Interop;
using Harbor.Core;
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

    private const int BottomLocation = TaskbarBackup.BottomLocation;
    private const int AutoHideIndex = TaskbarBackup.AutoHideIndex;
    private const int EdgeIndex = TaskbarBackup.EdgeIndex;
    private const byte AutoHideOn = TaskbarBackup.AutoHideOn;
    private const byte AutoHideOff = TaskbarBackup.AutoHideOff;
    private const byte BottomEdge = TaskbarBackup.BottomEdge;
    private const int WatchdogIntervalMs = 800;
    private const int WatchdogRediscoverTicks = 10;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string _backupPath;
    private readonly string _markerPath;
    private readonly object _gate = new();
    private readonly List<nint> _taskbarWindows = new();
    private TaskbarBackup? _backup;
    private Timer? _watchdog;
    private int _watchdogTicks;
    private volatile bool _applied;
    private volatile bool _disposed;

    public TaskbarService(string? directory = null)
    {
        _backupPath = directory is null
            ? DefaultBackupPath()
            : Path.Combine(directory, "taskbar-backup.json");
        _markerPath = Path.Combine(Path.GetDirectoryName(_backupPath)!, "taskbar-applied.marker");
    }

    private static string DefaultBackupPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Harbor",
        "taskbar-backup.json");

    private static string DefaultMarkerPath() => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Harbor",
        "taskbar-applied.marker");

    /// <summary>
    /// Cheap check used by "Harbor.exe --restore-taskbar" when it first asked a running instance
    /// to quit: only run emergency recovery if a backup is pending or the taskbar is still hidden.
    /// </summary>
    public static bool RecoveryPending()
    {
        try
        {
            var path = DefaultBackupPath();
            if (File.Exists(path) || File.Exists(path + ".tmp") || File.Exists(DefaultMarkerPath()))
            {
                return true;
            }

            var tray = NativeMethods.FindWindow("Shell_TrayWnd", null);
            return tray != nint.Zero && !NativeMethods.IsWindowVisible(tray);
        }
        catch (Exception)
        {
            return true;
        }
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
            // Keep the whole apply sequence under the same lock as Restore/Dispose so a concurrent
            // teardown or crash handler can never restore and delete the backup while Apply is
            // between its unlocked registry writes and its final hide step.
            lock (_gate)
            {
                if (_disposed)
                {
                    return false;
                }

                if (_backup is null)
                {
                    _backup = LoadBackup();
                    if (_backup is null)
                    {
                        var currentLocation = ReadLocation();
                        var settings = ReadStuckRects();
                        if (TaskbarBackup.IsHarborAppliedState(currentLocation, settings))
                        {
                            // The backup was lost, but the registry still carries Harbor's own
                            // layout. Never save that as the user's original configuration.
                            Log.Warn("Taskbar backup is missing or unreadable while the taskbar still has Harbor's settings; using a safe default restore target.");
                            _backup = TaskbarBackup.CreateSafeDefault(currentLocation, settings);
                        }
                        else
                        {
                            _backup = TaskbarBackup.Capture(currentLocation, settings);
                        }

                        PreserveInvalidBackup();
                        TryDeleteFile(_backupPath + ".tmp");
                        SaveBackup(_backup);
                    }
                }

                // Independent evidence that Harbor owns the current taskbar modification. If the
                // backup file is later lost or damaged while Harbor is running, recovery can still
                // tell that the taskbar needs resetting even if Explorer made it visible again.
                WriteAppliedMarker();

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
                HideTaskbarWindowsLocked(forceRefresh: true);
                _watchdog ??= new Timer(static state => ((TaskbarService)state!).OnWatchdog(), this, WatchdogIntervalMs, WatchdogIntervalMs);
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
    public void Restore() => RestoreCore(force: false);

    /// <summary>
    /// Crash-recovery entry point. Restores the saved backup when available; if the backup is
    /// missing or unreadable while the taskbar window is hidden (or a damaged backup file is
    /// present), it still shows the taskbar and resets it to a safe default (bottom, auto-hide
    /// off) instead of doing nothing. A healthy, visible taskbar with no backup is left alone.
    /// </summary>
    public bool EmergencyRestore() => RestoreCore(force: true);

    private bool RestoreCore(bool force)
    {
        // Hold the watchdog lock for the whole restore so an in-flight tick can never hide the
        // taskbar again after it is shown below, and so concurrent callers (exit, session end,
        // process-exit fallback) cannot interleave their registry and window changes.
        lock (_gate)
        {
            var backup = _backup ?? LoadBackup();
            var wasApplied = _applied;
            if (backup is null && !wasApplied && !force && !File.Exists(_markerPath))
            {
                return true;
            }

            try
            {
                var needsFallback = wasApplied || (force && NeedsFallbackRecovery());
                _applied = false;
                _watchdog?.Dispose();
                _watchdog = null;
                _taskbarWindows.Clear();
                _watchdogTicks = 0;

                if (backup is not null)
                {
                    using (var advanced = Registry.CurrentUser.OpenSubKey(AdvancedKey, writable: true))
                    {
                        if (advanced is not null)
                        {
                            if (backup.HadLocation)
                            {
                                advanced.SetValue(LocationValue, backup.Location, RegistryValueKind.DWord);
                            }
                            else
                            {
                                advanced.DeleteValue(LocationValue, throwOnMissingValue: false);
                            }
                        }
                    }

                    if (!RestoreStuckRects(backup))
                    {
                        WriteStuckRects(autoHide: backup.AutoHide, edge: backup.Edge);
                    }

                    AppBarNative.SetTaskbarState(backup.AutoHide ? AppBarNative.ABS_AUTOHIDE : AppBarNative.ABS_ALWAYSONTOP);
                    ShowTaskbarWindowsLocked(forceRefresh: true);
                    if (!AnyTaskbarWindowVisibleLocked())
                    {
                        // Explorer may be between taskbar windows during a restart. Keep the backup
                        // and marker so a later recovery attempt can retry and delete them only
                        // after the taskbar was actually shown.
                        Log.Warn("The Windows taskbar window was not available to show; keeping the taskbar backup for a later recovery attempt.");
                        return false;
                    }

                    _backup = null;
                    TryDeleteFile(_backupPath);
                    TryDeleteFile(_backupPath + ".tmp");
                    TryDeleteFile(_markerPath);
                    Log.Info(backup.Fallback
                        ? "Native taskbar restored to a safe default (the original taskbar setup could not be recovered)."
                        : "Native taskbar restored to its original position.");
                    return true;
                }

                if (!needsFallback)
                {
                    _backup = null;
                    Log.Info("No taskbar recovery was needed.");
                    return true;
                }

                // No usable backup, but Harbor had applied its changes or recovery was explicitly
                // requested (for example "Harbor.exe --restore-taskbar" after a crash).
                using (var advanced = Registry.CurrentUser.OpenSubKey(AdvancedKey, writable: true))
                {
                    if (advanced is not null && ReadLocation() is not null)
                    {
                        advanced.SetValue(LocationValue, BottomLocation, RegistryValueKind.DWord);
                    }
                }

                WriteStuckRects(autoHide: false, edge: BottomEdge);
                AppBarNative.SetTaskbarState(AppBarNative.ABS_ALWAYSONTOP);
                ShowTaskbarWindowsLocked(forceRefresh: true);
                if (!AnyTaskbarWindowVisibleLocked())
                {
                    Log.Warn("The Windows taskbar window was not available to show; keeping the recovery files for a later retry.");
                    return false;
                }

                // Remove the recovery evidence only after the safe-default writes and show call
                // completed, so an exception above leaves the evidence for the next retry. Keep it
                // too if the damaged backup could not be archived rather than deleting the last copy.
                if (!PreserveInvalidBackup())
                {
                    Log.Warn("Could not archive the damaged taskbar backup; keeping the recovery files for a later retry.");
                    return false;
                }
                TryDeleteFile(_backupPath + ".tmp");
                TryDeleteFile(_markerPath);
                _backup = null;
                Log.Warn("Taskbar backup was missing or unreadable; restored a safe default taskbar (bottom edge, auto-hide off).");
                return true;
            }
            catch (Exception ex)
            {
                // Keep the backup both in memory and on disk so a later recovery attempt can retry.
                Log.Warn("Could not restore the Windows taskbar", ex);
                return false;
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
                HideTaskbarWindowsLocked(forceRefresh: false);
            }
            catch (Exception)
            {
                // Explorer may be between taskbar windows during a restart; the next tick retries.
            }
        }
    }

    /// <summary>
    /// Refresh the cached taskbar window handles. Normal watchdog ticks validate the cached
    /// handles (typically one IsWindow call) instead of enumerating every top-level window; the
    /// full enumeration runs after an Explorer restart, when a cached handle is destroyed, and
    /// periodically to pick up newly created secondary taskbars.
    /// </summary>
    private void RefreshTaskbarWindows(bool forceRefresh)
    {
        if (!forceRefresh)
        {
            _watchdogTicks++;
            if (_watchdogTicks < WatchdogRediscoverTicks && CachedWindowsAreAlive())
            {
                return;
            }
        }

        _watchdogTicks = 0;
        _taskbarWindows.Clear();
        var primary = NativeMethods.FindWindow("Shell_TrayWnd", null);
        if (primary != nint.Zero)
        {
            _taskbarWindows.Add(primary);
        }

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            var className = new StringBuilder(64);
            NativeMethods.GetClassName(hwnd, className, className.Capacity);
            if (className.ToString().Equals("Shell_SecondaryTrayWnd", StringComparison.Ordinal)
                && !_taskbarWindows.Contains(hwnd))
            {
                _taskbarWindows.Add(hwnd);
            }

            return true;
        }, nint.Zero);
    }

    private bool CachedWindowsAreAlive()
    {
        if (_taskbarWindows.Count == 0)
        {
            return false;
        }

        foreach (var hwnd in _taskbarWindows)
        {
            if (!IsTaskbarWindow(hwnd))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsTaskbarWindow(nint hwnd)
    {
        if (!NativeMethods.IsWindow(hwnd))
        {
            return false;
        }

        // A handle can be reused for an unrelated top-level window between re-enumerations.
        // Re-check the class name before trusting a cached handle.
        var className = new StringBuilder(64);
        NativeMethods.GetClassName(hwnd, className, className.Capacity);
        var name = className.ToString();
        return name.Equals("Shell_TrayWnd", StringComparison.Ordinal)
            || name.Equals("Shell_SecondaryTrayWnd", StringComparison.Ordinal);
    }

    private bool AnyTaskbarWindowVisibleLocked()
    {
        foreach (var hwnd in _taskbarWindows)
        {
            if (NativeMethods.IsWindowVisible(hwnd))
            {
                return true;
            }
        }

        return false;
    }

    private void HideTaskbarWindowsLocked(bool forceRefresh)
    {
        RefreshTaskbarWindows(forceRefresh);
        foreach (var hwnd in _taskbarWindows)
        {
            if (NativeMethods.IsWindowVisible(hwnd))
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_HIDE);
            }
        }
    }

    private void ShowTaskbarWindowsLocked(bool forceRefresh)
    {
        RefreshTaskbarWindows(forceRefresh);
        foreach (var hwnd in _taskbarWindows)
        {
            if (!NativeMethods.IsWindowVisible(hwnd))
            {
                NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOWNOACTIVATE);
            }
        }
    }

    private bool NeedsFallbackRecovery()
    {
        RefreshTaskbarWindows(forceRefresh: true);
        foreach (var hwnd in _taskbarWindows)
        {
            if (!NativeMethods.IsWindowVisible(hwnd))
            {
                return true;
            }
        }

        // A damaged/partial backup or Harbor's applied-state marker is evidence Harbor was
        // managing the taskbar. Registry values alone are not: a user who prefers a bottom
        // auto-hide taskbar without Harbor looks the same, so a healthy visible taskbar is never
        // reset on that basis.
        return File.Exists(_backupPath)
            || File.Exists(_backupPath + ".tmp")
            || File.Exists(_markerPath);
    }

    private void WriteAppliedMarker()
    {
        try
        {
            File.WriteAllText(_markerPath, DateTimeOffset.Now.ToString("O"));
        }
        catch (Exception ex)
        {
            // The backup file still protects recovery; the marker is a secondary clue for the
            // case where that file is later deleted while Harbor is running.
            Log.Warn("Could not write the taskbar applied marker", ex);
        }
    }

    private static int? ReadLocation()
    {
        using var advanced = Registry.CurrentUser.OpenSubKey(AdvancedKey);
        return advanced?.GetValue(LocationValue) is int value ? value : null;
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
        var main = TryLoadBackup(_backupPath);
        if (main is not null)
        {
            // A leftover temp file is stale once the main backup is valid.
            TryDeleteFile(_backupPath + ".tmp");
            return main;
        }

        var tempPath = _backupPath + ".tmp";
        var temp = TryLoadBackup(tempPath);
        if (temp is null)
        {
            return null;
        }

        // Crash between writing the temp file and the atomic move: recover it as the real backup.
        // Preserve an unreadable main file first instead of overwriting the evidence.
        if (File.Exists(_backupPath) && !PreserveInvalidBackup())
        {
            Log.Warn("Could not archive the unreadable taskbar backup; keeping the valid temporary file for recovery.");
            return temp;
        }

        try
        {
            File.Move(tempPath, _backupPath, overwrite: true);
            Log.Info("Recovered the taskbar backup from its temporary file.");
        }
        catch (Exception ex)
        {
            Log.Warn("Could not promote the recovered taskbar backup", ex);
        }

        return temp;
    }

    private static TaskbarBackup? TryLoadBackup(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var json = File.ReadAllText(path);
            if (!TaskbarBackup.HasRequiredJsonFields(json))
            {
                Log.Warn($"Ignoring a partial or malformed taskbar backup: {Path.GetFileName(path)}");
                return null;
            }

            var backup = JsonSerializer.Deserialize<TaskbarBackup>(json, JsonOptions);
            if (backup is null || !backup.IsValid())
            {
                Log.Warn($"Ignoring an unreadable taskbar backup: {Path.GetFileName(path)}");
                return null;
            }

            return backup;
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not read the taskbar backup {Path.GetFileName(path)}", ex);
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
            Log.Warn($"Preserved an unreadable taskbar backup as {Path.GetFileName(corruptPath)}.");
            return true;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not preserve the unreadable taskbar backup", ex);
            return false;
        }
    }

    private void SaveBackup(TaskbarBackup backup)
    {
        // Write to a flushed sibling temp file and swap it in atomically so a crash or power loss
        // cannot leave a truncated backup: without the original backup the user's taskbar setup
        // would not be recoverable.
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
}
