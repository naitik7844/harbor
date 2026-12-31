using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Harbor.App.Services;
using Harbor.Core;

namespace Harbor.App;

public partial class App : Application
{
    private const string ActivateEventName = @"Local\Harbor.Activate";
    private const string ExitEventName = @"Local\Harbor.Exit";
    private const string ExitArgument = "--exit";
    private const string RestoreTaskbarArgument = "--restore-taskbar";

    private Mutex? _mutex;
    private bool _ownsMutex;
    private EventWaitHandle? _activateEvent;
    private EventWaitHandle? _exitEvent;
    private Thread? _listener;
    private volatile bool _exiting;

    private SettingsStore? _settingsStore;
    private TaskbarService? _taskbar;
    private ThemeService? _theme;
    private AppCatalogService? _catalog;
    private WindowTrackerService? _tracker;
    private IconService? _icons;
    private DockWindow? _dock;
    private TopBarWindow? _bar;
    private LaunchpadWindow? _launchpad;
    private MenuBar.TrafficLightsWindow? _trafficLights;
    private TrayIconService? _tray;
    private DesktopIconService? _desktopIcons;
    private DesktopIconOverlayWindow? _desktopOverlay;
    private DispatcherTimer? _desktopTidyTimer;
    private DispatcherTimer? _dockRefreshTimer;
    private int _desktopIconBusy;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var args = e.Args ?? [];
        var exitOnly = args.Any(a => a.Equals(ExitArgument, StringComparison.OrdinalIgnoreCase));
        var restoreOnly = args.Any(a => a.Equals(RestoreTaskbarArgument, StringComparison.OrdinalIgnoreCase));

        _mutex = new Mutex(initiallyOwned: true, name: @"Local\Harbor.Shell", createdNew: out var createdNew);
        _ownsMutex = createdNew;
        var askedExistingToExit = false;
        if (!createdNew)
        {
            if (exitOnly)
            {
                // Scripts ask the running instance to exit through a dedicated event so it can
                // restore the taskbar in an orderly way.
                SignalExistingInstance(ExitEventName, attempts: 10);
                Shutdown();
                return;
            }

            if (restoreOnly)
            {
                // Ask a running instance to exit cleanly (it restores its own state), then wait for
                // it to release the single-instance mutex. If it is hung, the install/uninstall
                // scripts can still stop it and restore the backup directly.
                SignalExistingInstance(ExitEventName, attempts: 10);
                askedExistingToExit = true;
                var acquired = false;
                try
                {
                    acquired = _mutex.WaitOne(TimeSpan.FromSeconds(6));
                }
                catch (AbandonedMutexException)
                {
                    acquired = true;
                }

                if (!acquired)
                {
                    Log.Warn("Harbor is still running and did not exit in time; stop it with scripts\\install.ps1 or scripts\\uninstall.ps1 and run --restore-taskbar again.");
                    Shutdown(2);
                    return;
                }

                _ownsMutex = true;
            }
            else
            {
                // A normal second launch opens Launchpad instead.
                SignalExistingInstance(ActivateEventName);
                Shutdown();
                return;
            }
        }

        if (restoreOnly)
        {
            // Crash recovery entry point: put the taskbar back from the saved backup without
            // starting the shell or taking the taskbar down again.
            var recoveryAttempted = true;
            try
            {
                if (!askedExistingToExit || TaskbarService.RecoveryPending())
                {
                    using var recovery = new TaskbarService();
                    recovery.EmergencyRestore();
                }

                AppearanceGuard.RestorePendingDefault();
            }
            catch (Exception ex)
            {
                recoveryAttempted = false;
                Log.Warn("Could not restore the taskbar from the command line", ex);
            }

            var pending = TaskbarService.RecoveryPending() || AppearanceGuard.RecoveryPending();
            if (pending || !recoveryAttempted)
            {
                Log.Warn("Taskbar recovery from the command line did not finish; run scripts\\restore-harbor.ps1 or check harbor.log.");
                Shutdown(1);
                return;
            }

            Shutdown();
            return;
        }

        if (exitOnly)
        {
            Shutdown();
            return;
        }

        try
        {
            _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        }
        catch (Exception ex)
        {
            Log.Warn("Could not create the exit event", ex);
        }

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Warn("Unhandled UI exception", args.Exception);
            args.Handled = true;
        };

        try
        {
            _settingsStore = new SettingsStore();
            _theme = new ThemeService();
            _catalog = new AppCatalogService();
            _catalog.Load();

            if (!_settingsStore.Existed)
            {
                _settingsStore.Settings.PinnedApps = _catalog.DefaultPins().ToList();
                _settingsStore.Save();
            }

            _tracker = new WindowTrackerService
            {
                HideOnFullscreen = _settingsStore.Settings.Dock.HideOnFullscreen,
            };
            _icons = new IconService();

            SyncStartWithWindows();

            // Remove the native taskbar from view while Harbor runs: it is moved to the bottom
            // and auto-hidden in the shell settings and its window is hidden, so Harbor's bar is
            // the only bar. It is shown again and restored to the saved original setup when
            // Harbor exits or "macOS Desktop Mode" is turned off in the orb menu or tray menu.
            // Must happen before the bar is shown so the work area is settled from the first frame.
            _taskbar = new TaskbarService();
            AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            SessionEnding += OnSessionEnding;
            if (_settingsStore.Settings.Taskbar.AutoHideNative)
            {
                _taskbar.Apply();
            }

            _dock = new DockWindow(
                _settingsStore,
                _catalog,
                _tracker,
                _icons,
                _theme,
                OpenLaunchpad,
                () => _settingsStore.Settings.General.StartWithWindows,
                SetStartWithWindows);
            var shellActions = new MenuBar.HarborShellActions
            {
                IsTaskbarHidden = () => _settingsStore?.Settings.Taskbar.AutoHideNative ?? true,
                SetTaskbarHidden = SetAutoHideNativeTaskbar,
                ToggleAppearance = ToggleAppearance,
                GetAutoTidyIcons = () => _settingsStore?.Settings.Desktop.AutoTidyIcons ?? true,
                SetAutoTidyIcons = enabled => SetAutoTidyDesktopIcons(enabled, tidyNow: true),
                RestoreIconLayout = () => RunDesktopIcons(tidy: false),
                HasIconBackup = () => _desktopIcons?.HasBackup ?? false,
                OpenSettingsFile = () =>
                {
                    if (_settingsStore is not null)
                    {
                        ShellLauncher.Launch(_settingsStore.FilePath, null, null);
                    }
                },
                Quit = ExitHarbor,
            };
            _bar = new TopBarWindow(_settingsStore, _catalog, _tracker, _icons, _theme, OpenLaunchpad, shellActions);
            _launchpad = new LaunchpadWindow(_catalog, _tracker, _icons);
            _launchpad.Dismissed += OnLaunchpadDismissed;

            _trafficLights = new MenuBar.TrafficLightsWindow(
                () => _bar?.IsOverlaySuppressed == true || _launchpad?.IsOpen == true,
                _settingsStore.Settings.MenuBar.ShowWindowTrafficLights,
                () => _bar?.BarBottomPixels ?? 0);

            _dock.Show();
            _bar.Show();
            _tracker.Start();

            _tray = new TrayIconService(BuildTrayMenu, OpenLaunchpad, "Harbor");
            StartActivationListener();

            // Tidy the desktop icons shortly after startup, once the bar's AppBar band and the Dock
            // have their final size, so the layout is planned against the real work area and Dock.
            _desktopIcons = new DesktopIconService();
            _desktopOverlay = new DesktopIconOverlayWindow(_desktopIcons);
            _desktopOverlay.Show();
            _desktopTidyTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(1500),
            };
            _desktopTidyTimer.Tick += OnDesktopTidyTimer;
            if (_settingsStore.Settings.Desktop.AutoTidyIcons)
            {
                _desktopTidyTimer.Start();
            }

            // One-shot follow-up that re-centres the Dock after the shell has settled a work-area
            // change (taskbar toggle, resolution or scale change). The Dock also listens to
            // SystemParameters.WorkArea itself; this covers updates that arrive late.
            _dockRefreshTimer = new DispatcherTimer(DispatcherPriority.Background)
            {
                Interval = TimeSpan.FromMilliseconds(650),
            };
            _dockRefreshTimer.Tick += (_, _) =>
            {
                _dockRefreshTimer?.Stop();
                _dock?.RefreshPlacement();
            };

            Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
            Log.Info("Harbor started.");
        }
        catch (Exception ex)
        {
            Log.Warn("Failed to start Harbor", ex);
            MessageBox.Show(
                "Harbor could not start. See %APPDATA%\\Harbor\\harbor.log for details.\n\n" + ex.Message,
                "Harbor",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void OpenLaunchpad()
    {
        if (_launchpad is null || _catalog is null || _settingsStore is null)
        {
            return;
        }

        if (_launchpad.IsOpen)
        {
            _launchpad.BringToFront();
            return;
        }

        _dock?.SetSuppressed(true);

        try
        {
            var started = Environment.TickCount64;
            _launchpad.ShowOverlay(_catalog, _settingsStore.Settings.Launcher);
            _bar?.SetLaunchpadOpen(true);
            Log.Info($"Launchpad opened in {Environment.TickCount64 - started} ms.");
        }
        catch (Exception ex)
        {
            Log.Warn("Could not open Launchpad", ex);
            OnLaunchpadDismissed();
        }
    }

    private void OnLaunchpadDismissed()
    {
        _dock?.SetSuppressed(false);
        _bar?.SetLaunchpadOpen(false);
        _tracker?.RequestRefresh();
    }

    private void ShowDock()
    {
        if (_launchpad?.IsOpen == true)
        {
            _launchpad.Dismiss();
        }

        _dock?.Reveal();
    }

    private ContextMenu BuildTrayMenu()
    {
        var menu = new ContextMenu();
        AddMenuItem(menu, "Open Launchpad", OpenLaunchpad);
        AddMenuItem(menu, "Show Dock", ShowDock);

        var startWithWindows = new MenuItem
        {
            Header = "Start with Windows",
            IsCheckable = true,
            IsChecked = _settingsStore?.Settings.General.StartWithWindows ?? false,
        };
        startWithWindows.Click += (_, _) => SetStartWithWindows(startWithWindows.IsChecked);
        menu.Items.Add(startWithWindows);

        var trafficLights = new MenuItem
        {
            Header = "Window Traffic Lights",
            IsCheckable = true,
            IsChecked = _settingsStore?.Settings.MenuBar.ShowWindowTrafficLights ?? true,
        };
        trafficLights.Click += (_, _) => SetShowWindowTrafficLights(trafficLights.IsChecked);
        menu.Items.Add(trafficLights);

        var desktopMode = new MenuItem
        {
            Header = "macOS Desktop Mode",
            IsCheckable = true,
            IsChecked = _settingsStore?.Settings.Taskbar.AutoHideNative ?? true,
        };
        desktopMode.Click += (_, _) => SetAutoHideNativeTaskbar(desktopMode.IsChecked);
        menu.Items.Add(desktopMode);

        var autoTidyIcons = new MenuItem
        {
            Header = "Tidy Desktop Icons",
            IsCheckable = true,
            IsChecked = _settingsStore?.Settings.Desktop.AutoTidyIcons ?? true,
        };
        autoTidyIcons.Click += (_, _) => SetAutoTidyDesktopIcons(autoTidyIcons.IsChecked, tidyNow: true);
        menu.Items.Add(autoTidyIcons);

        var restoreIcons = new MenuItem
        {
            Header = "Restore Icon Layout",
            IsEnabled = _desktopIcons?.HasBackup ?? false,
        };
        restoreIcons.Click += (_, _) => RunDesktopIcons(tidy: false);
        menu.Items.Add(restoreIcons);

        menu.Items.Add(new Separator());
        AddMenuItem(menu, "Exit Harbor", ExitHarbor);
        return menu;
    }

    private static void AddMenuItem(ContextMenu menu, string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private void ToggleAppearance()
    {
        if (_theme?.ToggleAppearance() != true)
        {
            Log.Warn("Could not change the Windows app theme");
        }
    }

    private void SyncStartWithWindows()
    {
        if (_settingsStore is null)
        {
            return;
        }

        AutoStartService.Sync(_settingsStore.Settings.General.StartWithWindows, AutoStartService.CurrentExecutablePath);
    }

    private void SetStartWithWindows(bool enabled)
    {
        if (_settingsStore is null)
        {
            return;
        }

        if (_settingsStore.Settings.General.StartWithWindows == enabled)
        {
            return;
        }

        _settingsStore.Settings.General.StartWithWindows = enabled;
        try
        {
            _settingsStore.Save();
        }
        catch (Exception ex)
        {
            Log.Warn("Could not save settings", ex);
        }

        AutoStartService.Sync(enabled, AutoStartService.CurrentExecutablePath);
    }

    private void SetShowWindowTrafficLights(bool enabled)
    {
        if (_settingsStore is null)
        {
            return;
        }

        if (_settingsStore.Settings.MenuBar.ShowWindowTrafficLights == enabled)
        {
            return;
        }

        _settingsStore.Settings.MenuBar.ShowWindowTrafficLights = enabled;
        try
        {
            _settingsStore.Save();
        }
        catch (Exception ex)
        {
            Log.Warn("Could not save settings", ex);
        }

        _trafficLights?.SetEnabled(enabled);
    }

    private void SetAutoHideNativeTaskbar(bool enabled)
    {
        if (_settingsStore is null)
        {
            return;
        }

        if (_settingsStore.Settings.Taskbar.AutoHideNative == enabled)
        {
            return;
        }

        _settingsStore.Settings.Taskbar.AutoHideNative = enabled;
        try
        {
            _settingsStore.Save();
        }
        catch (Exception ex)
        {
            Log.Warn("Could not save settings", ex);
        }

        if (enabled)
        {
            _taskbar?.Apply();
        }
        else
        {
            _taskbar?.Restore();
        }

        // Explorer applies the taskbar's new location asynchronously: make the bar re-negotiate
        // its AppBar band now and for a short while afterwards so it sits below a restored
        // top-docked taskbar instead of covering it (and returns to the top edge when hidden).
        _bar?.RefreshBandAfterTaskbarChange();

        // Moving the taskbar changes the work area: re-centre the Dock above it and re-tidy the
        // icons below the bar if enabled.
        _dock?.RefreshPlacement();
        ScheduleDockRefresh();
        if (_settingsStore.Settings.Desktop.AutoTidyIcons)
        {
            ScheduleDesktopTidy(TimeSpan.FromMilliseconds(1100));
        }
    }

    private void OnDesktopTidyTimer(object? sender, EventArgs e)
    {
        _desktopTidyTimer?.Stop();
        if (_settingsStore?.Settings.Desktop.AutoTidyIcons == true)
        {
            RunDesktopIcons(tidy: true);
        }
    }

    private void ScheduleDesktopTidy(TimeSpan delay)
    {
        if (_desktopTidyTimer is null)
        {
            return;
        }

        _desktopTidyTimer.Stop();
        _desktopTidyTimer.Interval = delay;
        _desktopTidyTimer.Start();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (_exiting)
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            _dock?.RefreshPlacement();
            ScheduleDockRefresh();
            if (_settingsStore?.Settings.Desktop.AutoTidyIcons == true)
            {
                // Give the shell a moment to settle the new resolution/scale before planning.
                ScheduleDesktopTidy(TimeSpan.FromMilliseconds(900));
            }
        });
    }

    private void ScheduleDockRefresh()
    {
        if (_dockRefreshTimer is null)
        {
            return;
        }

        _dockRefreshTimer.Stop();
        _dockRefreshTimer.Start();
    }

    private void SetAutoTidyDesktopIcons(bool enabled, bool tidyNow)
    {
        if (_settingsStore is null)
        {
            return;
        }

        if (_settingsStore.Settings.Desktop.AutoTidyIcons != enabled)
        {
            _settingsStore.Settings.Desktop.AutoTidyIcons = enabled;
            try
            {
                _settingsStore.Save();
            }
            catch (Exception ex)
            {
                Log.Warn("Could not save settings", ex);
            }
        }

        if (!enabled)
        {
            _desktopTidyTimer?.Stop();
            return;
        }

        if (tidyNow)
        {
            ScheduleDesktopTidy(TimeSpan.FromMilliseconds(350));
        }
        else
        {
            _desktopTidyTimer?.Start();
        }
    }

    /// <summary>
    /// Runs one desktop icon operation on its own STA thread so the shell COM calls never block
    /// the UI thread (the first ShellWindows connection can take a few hundred milliseconds).
    /// </summary>
    private void RunDesktopIcons(bool tidy)
    {
        var service = _desktopIcons;
        if (service is null || Interlocked.CompareExchange(ref _desktopIconBusy, 1, 0) != 0)
        {
            return;
        }

        var reserved = _dock?.GetReservedRectPixels();
        var thread = new Thread(() =>
        {
            try
            {
                if (tidy)
                {
                    var result = service.Tidy(reserved);
                    if (result.Success)
                    {
                        Log.Info($"Desktop icons arranged on a clean grid ({result.Placed}/{result.Total} placed{(result.BackupCreated ? ", original layout backed up" : "")}).");
                    }
                    else
                    {
                        Log.Warn("Desktop icons were not tidied: " + (result.Error ?? "unknown error"));
                    }
                }
                else
                {
                    var result = service.Restore();
                    if (result.Success)
                    {
                        Log.Info($"Desktop icon layout restored ({result.Restored}/{result.Total} icons).");
                        Dispatcher.BeginInvoke(() => SetAutoTidyDesktopIcons(false, tidyNow: false));
                    }
                    else
                    {
                        Log.Warn("Desktop icon layout was not restored: " + (result.Error ?? "unknown error"));
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Desktop icon operation failed", ex);
            }
            finally
            {
                Interlocked.Exchange(ref _desktopIconBusy, 0);
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => _desktopOverlay?.RequestRefresh()));
            }
        })
        {
            IsBackground = true,
            Name = tidy ? "Harbor desktop tidy" : "Harbor desktop restore",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private void StartActivationListener()
    {
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        _listener = new Thread(() =>
        {
            var waitHandles = _exitEvent is not null
                ? new WaitHandle[] { _activateEvent, _exitEvent }
                : new WaitHandle[] { _activateEvent };
            while (!_exiting)
            {
                int signaled;
                try
                {
                    signaled = WaitHandle.WaitAny(waitHandles, 1000);
                }
                catch (Exception)
                {
                    break;
                }

                if (_exiting)
                {
                    break;
                }

                if (signaled == 0)
                {
                    Dispatcher.BeginInvoke(OpenLaunchpad);
                }
                else if (signaled == 1)
                {
                    // Asked to quit by a script or by "Harbor.exe --exit": shut down cleanly so
                    // OnExit restores the native taskbar before the process goes away.
                    Dispatcher.BeginInvoke(ExitHarbor);
                    break;
                }
            }
        })
        {
            IsBackground = true,
            Name = "Harbor activation listener",
        };
        _listener.Start();
    }

    private static void SignalExistingInstance(string eventName, int attempts = 4)
    {
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            try
            {
                using var handle = EventWaitHandle.OpenExisting(eventName);
                handle.Set();
                return;
            }
            catch (WaitHandleCannotBeOpenedException)
            {
                Thread.Sleep(60);
            }
            catch (Exception)
            {
                return;
            }
        }
    }

    private static void ExitHarbor()
    {
        Current.Shutdown();
    }

    private void OnSessionEnding(object? sender, SessionEndingCancelEventArgs e)
    {
        // Windows is signing out or shutting down: put the user's taskbar and appearance setup
        // back before the process goes away, even if the normal WPF exit path is cut short.
        DesktopIconOverlayWindow.RestoreNativeDesktopIcons();
        TryRestoreTaskbar();
        TryRestoreAppearance();
    }

    private void OnProcessExit(object? sender, EventArgs e)
    {
        // Last-chance recovery for an unhandled exception or Environment.Exit: runs after OnExit
        // too, where Restore is a no-op because the watchdog is stopped and the backup removed.
        DesktopIconOverlayWindow.RestoreNativeDesktopIcons();
        TryRestoreTaskbar();
        TryRestoreAppearance();
    }

    private void OnUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        // A crashing process may or may not run ProcessExit; try both restores immediately.
        DesktopIconOverlayWindow.RestoreNativeDesktopIcons();
        TryRestoreTaskbar();
        TryRestoreAppearance();
    }

    private void TryRestoreTaskbar()
    {
        try
        {
            // Give the Dock's AppBar strip back first so the restored taskbar negotiates against
            // the full work area instead of stacking on top of a stale reservation.
            _dock?.ReleaseAppBar();
            _taskbar?.Restore();
        }
        catch (Exception)
        {
            // Recovery during teardown must never throw.
        }
    }

    private void TryRestoreAppearance()
    {
        try
        {
            _theme?.RestoreOriginalAppearance();
        }
        catch (Exception)
        {
            // Recovery during teardown must never throw.
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _exiting = true;
        try
        {
            _activateEvent?.Set();
        }
        catch (Exception)
        {
        }

        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _desktopTidyTimer?.Stop();
        _dockRefreshTimer?.Stop();
        _listener?.Join(500);

        // Restore Windows state before tearing down UI windows and before unhooking the
        // last-chance handlers: if any cleanup step throws, the taskbar/appearance are already
        // restored, and ProcessExit/UnhandledException can still retry if a restore failed.
        _desktopOverlay?.Dispose();
        _desktopOverlay = null;
        DesktopIconOverlayWindow.RestoreNativeDesktopIcons();
        TryRestoreTaskbar();
        TryRestoreAppearance();

        _tray?.Dispose();
        _trafficLights?.Dispose();
        _launchpad?.Dispose();
        _bar?.Dispose();
        _taskbar?.Dispose();
        _theme?.Dispose();
        _dock?.Dispose();
        _tracker?.Stop();
        _activateEvent?.Dispose();
        _exitEvent?.Dispose();
        SessionEnding -= OnSessionEnding;
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
        AppDomain.CurrentDomain.UnhandledException -= OnUnhandledException;

        if (_ownsMutex && _mutex is not null)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
            }
        }

        _mutex?.Dispose();
        base.OnExit(e);
    }
}
