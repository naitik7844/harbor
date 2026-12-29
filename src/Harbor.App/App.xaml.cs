using System.Windows;
using Harbor.App.Services;

namespace Harbor.App;

public partial class App : Application
{
    private Mutex? _mutex;
    private bool _ownsMutex;
    private DockWindow? _dock;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _mutex = new Mutex(initiallyOwned: true, name: @"Local\Harbor.Shell", createdNew: out var createdNew);
        _ownsMutex = createdNew;
        if (!createdNew)
        {
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Warn("Unhandled UI exception", args.Exception);
            args.Handled = true;
        };

        try
        {
            var settingsStore = new SettingsStore();
            var catalog = new AppCatalogService();
            catalog.Load();

            if (!settingsStore.Existed)
            {
                settingsStore.Settings.PinnedApps = catalog.DefaultPins().ToList();
                settingsStore.Save();
            }

            var tracker = new WindowTrackerService
            {
                HideOnFullscreen = settingsStore.Settings.Dock.HideOnFullscreen,
            };
            var icons = new IconService();

            _dock = new DockWindow(settingsStore, catalog, tracker, icons);
            MainWindow = _dock;
            _dock.Show();
            tracker.Start();
            Log.Info("Harbor dock started.");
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

    protected override void OnExit(ExitEventArgs e)
    {
        _dock?.Dispose();
        if (_ownsMutex && _mutex is not null)
        {
            _mutex.ReleaseMutex();
        }

        _mutex?.Dispose();
        base.OnExit(e);
    }
}
