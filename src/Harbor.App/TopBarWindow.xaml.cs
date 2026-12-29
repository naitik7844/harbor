using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Harbor.App.Interop;
using Harbor.App.Services;
using Harbor.Core;

namespace Harbor.App;

/// <summary>
/// Slim system bar at the top of the primary monitor's work area: launcher button, window
/// controls (close leftmost) followed by the active app's icon and name, and a live clock. It
/// never activates, so clicking its buttons does not take focus away from the app being controlled.
/// </summary>
public partial class TopBarWindow : Window, IDisposable
{
    private const double BarHeight = 32;

    private readonly AppCatalogService _catalog;
    private readonly WindowTrackerService _tracker;
    private readonly IconService _icons;
    private readonly Action _openLaunchpad;
    private readonly DispatcherTimer _clockTimer;

    private TopBarState _state = new();
    private bool _suppressed;
    private bool _disposed;

    public TopBarWindow(
        SettingsStore settingsStore,
        AppCatalogService catalog,
        WindowTrackerService tracker,
        IconService icons,
        Action openLaunchpad)
    {
        _catalog = catalog;
        _tracker = tracker;
        _icons = icons;
        _openLaunchpad = openLaunchpad;

        InitializeComponent();

        SourceInitialized += OnSourceInitialized;
        Closed += (_, _) => Dispose();
        _tracker.Changed += OnTrackerChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;

        _clockTimer = new DispatcherTimer(DispatcherPriority.Background);
        _clockTimer.Tick += (_, _) => UpdateClock();
        UpdateClock();
        Reposition();
        UpdateActiveApp();
        RefreshVisibility();
    }

    public void SetSuppressed(bool suppressed)
    {
        _suppressed = suppressed;
        RefreshVisibility();
    }

    public void RefreshVisibility()
    {
        if (_disposed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(RefreshVisibility);
            return;
        }

        var hide = _tracker.IsFullscreen || _suppressed;
        var target = hide ? Visibility.Hidden : Visibility.Visible;
        if (Visibility != target)
        {
            Visibility = target;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _clockTimer.Stop();
        _tracker.Changed -= OnTrackerChanged;
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        GC.SuppressFinalize(this);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        // WS_EX_NOACTIVATE keeps the foreground app active while its controls are clicked;
        // WS_EX_TOOLWINDOW keeps the bar out of Alt+Tab.
        var hwnd = new WindowInteropHelper(this).Handle;
        var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (nint)exStyle);
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!string.IsNullOrEmpty(e.PropertyName)
            && !e.PropertyName.Equals(nameof(SystemParameters.WorkArea), StringComparison.Ordinal))
        {
            return;
        }

        Dispatcher.BeginInvoke(Reposition);
    }

    private void Reposition()
    {
        if (_disposed)
        {
            return;
        }

        var workArea = SystemParameters.WorkArea;
        Left = workArea.Left;
        Top = workArea.Top;
        Width = Math.Max(320, workArea.Width);
        Height = BarHeight;
    }

    private void UpdateClock()
    {
        var now = DateTime.Now;
        ClockText.Text = TopBar.FormatClock(now);
        DateText.Text = TopBar.FormatDate(now);

        _clockTimer.Stop();
        var delay = TopBar.TimeUntilNextMinute(now) + TimeSpan.FromMilliseconds(80);
        _clockTimer.Interval = delay < TimeSpan.FromMilliseconds(200) ? TimeSpan.FromMilliseconds(200) : delay;
        _clockTimer.Start();
    }

    private void OnTrackerChanged()
    {
        if (_disposed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(OnTrackerChanged);
            return;
        }

        RefreshVisibility();
        if (!_tracker.IsFullscreen && !_suppressed)
        {
            UpdateActiveApp();
        }
    }

    private void UpdateActiveApp()
    {
        _state = TopBar.FromGroups(_tracker.Groups);
        if (!_state.HasActiveWindow)
        {
            AppCluster.Visibility = Visibility.Collapsed;
            return;
        }

        var group = _tracker.Groups.FirstOrDefault(g => g.ActiveWindow?.Handle == _state.ActiveHandle);
        var entry = FindCatalogEntry(group);

        // The bar shows the app's name only ("Notepad", "Google Chrome"), not the window or
        // tab title ("my.ini - Notepad"). Preferred order: the same catalogue name the dock
        // and Launchpad use, then the executable's friendly name, then the window title.
        AppTitle.Text = ResolveAppName(entry);
        AppIcon.Source = ResolveAppIcon(entry, group);
        AppCluster.Visibility = Visibility.Visible;
    }

    private AppEntry? FindCatalogEntry(AppWindowGroup? group)
    {
        var exe = group?.ActiveWindow?.ExecutablePath ?? "";
        var entry = exe.Length > 0 ? _catalog.FindForExecutable(exe) : null;
        if (entry is null && group is not null && WindowFilter.IsFrameKey(group.Key))
        {
            entry = _catalog.FindByName(group.DisplayName);
        }

        return entry;
    }

    private string ResolveAppName(AppEntry? entry)
    {
        if (entry is not null && !string.IsNullOrWhiteSpace(entry.Name))
        {
            return entry.Name;
        }

        return string.IsNullOrWhiteSpace(_state.AppName) ? _state.Title : _state.AppName;
    }

    private ImageSource ResolveAppIcon(AppEntry? entry, AppWindowGroup? group)
    {
        if (entry is not null)
        {
            return _icons.Resolve(entry.IconPath, entry.IconIndex, entry.TargetPath, entry.Name);
        }

        var exe = group?.ActiveWindow?.ExecutablePath ?? "";
        return _icons.Resolve(exe, 0, exe, _state.AppName);
    }

    private void OnLauncherClick(object sender, RoutedEventArgs e) => _openLaunchpad();

    private void OnMinimizeClick(object sender, RoutedEventArgs e)
    {
        if (_state.ActiveHandle != 0)
        {
            _tracker.MinimizeWindow(_state.ActiveHandle);
        }
    }

    private void OnMaximizeClick(object sender, RoutedEventArgs e)
    {
        if (_state.ActiveHandle != 0)
        {
            _tracker.ToggleMaximize(_state.ActiveHandle);
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        if (_state.ActiveHandle != 0)
        {
            _tracker.CloseWindow(_state.ActiveHandle);
        }
    }
}
