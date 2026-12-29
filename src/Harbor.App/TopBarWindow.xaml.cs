using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Harbor.App.Interop;
using Harbor.App.Services;
using Harbor.Core;

namespace Harbor.App;

/// <summary>
/// macOS-style menu bar at the top of the primary monitor's work area: Apple menu, active app
/// name and its menus on the left; input language, Control Center, Wi-Fi, Bluetooth, volume,
/// battery and date/time on the right. It never activates, so using it keeps the foreground app
/// focused. The background is real acrylic blur tinted for the current Windows theme.
/// </summary>
public partial class TopBarWindow : Window, IDisposable
{
    public const double BarHeight = 30;
    private const int NetworkPollTicks = 5;

    private readonly AppCatalogService _catalog;
    private readonly WindowTrackerService _tracker;
    private readonly IconService _icons;
    private readonly ThemeService _theme;
    private readonly Action _openLaunchpad;
    private readonly DispatcherTimer _clockTimer;
    private readonly SystemStatusService _systemStatus = new();
    private readonly DispatcherTimer _statusTimer;

    private TopBarState _state = new();
    private SystemStatusSnapshot _appliedStatus = new();
    private nint _settingsWindow;
    private bool _statusApplied;
    private int _statusTicks;
    private bool _launchpadOpen;
    private bool _disposed;

    public TopBarWindow(
        SettingsStore settingsStore,
        AppCatalogService catalog,
        WindowTrackerService tracker,
        IconService icons,
        ThemeService theme,
        Action openLaunchpad)
    {
        _catalog = catalog;
        _tracker = tracker;
        _icons = icons;
        _theme = theme;
        _openLaunchpad = openLaunchpad;

        InitializeComponent();
        ApplyTheme();

        _theme.Changed += OnThemeChanged;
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

        _statusTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _statusTimer.Tick += (_, _) => OnStatusTick();
        RefreshSystemStatus(readNetwork: true);
        _statusTimer.Start();
    }

    /// <summary>
    /// Keeps the bar visible over Launchpad (which covers the work area and is topmost). While
    /// Launchpad is open the bar shows "Launchpad" as the active app, like macOS does.
    /// </summary>
    public void SetLaunchpadOpen(bool open)
    {
        if (_disposed || _launchpadOpen == open)
        {
            return;
        }

        _launchpadOpen = open;
        UpdateActiveApp();
        if (open)
        {
            EnsureOnTop();
        }
        else
        {
            RefreshVisibility();
        }
    }

    /// <summary>Re-raise the bar to the top of the topmost band without activating it.</summary>
    public void EnsureOnTop()
    {
        if (_disposed)
        {
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != nint.Zero)
        {
            NativeMethods.SetWindowPos(
                hwnd,
                NativeMethods.HWND_TOPMOST,
                0,
                0,
                0,
                0,
                NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        }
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

        var target = _tracker.IsFullscreen ? Visibility.Hidden : Visibility.Visible;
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
        _statusTimer.Stop();
        _systemStatus.Dispose();
        _theme.Changed -= OnThemeChanged;
        _tracker.Changed -= OnTrackerChanged;
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        GC.SuppressFinalize(this);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero)
        {
            return;
        }

        // WS_EX_NOACTIVATE keeps the foreground app active while the bar is clicked;
        // WS_EX_TOOLWINDOW keeps the bar out of Alt+Tab.
        var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (nint)exStyle);
        ApplyBackdrop();
    }

    private void OnThemeChanged()
    {
        if (_disposed)
        {
            return;
        }

        ApplyTheme();
        RefreshSystemStatus(readNetwork: false);
    }

    private void ApplyTheme()
    {
        var palette = _theme.Palette;
        Resources["BarText"] = palette.TextPrimary;
        Resources["BarTextSecondary"] = palette.TextSecondary;
        Resources["BarTextDisabled"] = palette.TextDisabled;
        Resources["BarHover"] = palette.Hover;
        Resources["BarPressed"] = palette.Pressed;
        Resources["BarActive"] = palette.Active;
        Resources["BarDanger"] = palette.Danger;

        Bar.BorderBrush = palette.BarBorder;
        Bar.Background = palette.UseAcrylic ? palette.BarOverlay : palette.BarOpaque;
        ApplyBackdrop();
    }

    private void ApplyBackdrop()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero)
        {
            return;
        }

        var palette = _theme.Palette;
        BackdropNative.ApplyAcrylic(hwnd, palette.UseAcrylic, palette.BarTint);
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
        DateTimeText.Text = $"{TopBar.FormatDate(now)} {TopBar.FormatClock(now)}";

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
        if (!_tracker.IsFullscreen)
        {
            UpdateActiveApp();
        }

        // The foreground app changed, so its keyboard layout may differ: refresh the language
        // indicator straight away instead of waiting for the next status tick.
        RefreshSystemStatus(readNetwork: false);
    }

    private void OnStatusTick()
    {
        if (_disposed)
        {
            return;
        }

        _statusTicks++;
        if (_launchpadOpen)
        {
            // Launchpad activates itself, so keep the bar above it while it is open.
            EnsureOnTop();
        }

        RefreshSystemStatus(readNetwork: _statusTicks % NetworkPollTicks == 0);
    }

    private void RefreshSystemStatus(bool readNetwork)
    {
        if (_disposed)
        {
            return;
        }

        ApplySystemStatus(_systemStatus.Read(NativeMethods.GetForegroundWindow(), readNetwork));
    }

    private void ApplySystemStatus(SystemStatusSnapshot status)
    {
        var previous = _appliedStatus;
        var first = !_statusApplied;

        if (first || !string.Equals(status.InputLanguage, previous.InputLanguage, StringComparison.Ordinal))
        {
            LanguageText.Text = status.InputLanguage;
            LanguageButton.Visibility = status.InputLanguage.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            LanguageButton.ToolTip = SystemStatus.DescribeInputLanguage(status.InputLanguage, _systemStatus.CanSwitchInputLanguage);
        }

        if (first || status.Network != previous.Network)
        {
            WifiSlash.Visibility = status.Network == NetworkKind.None ? Visibility.Visible : Visibility.Collapsed;
            WifiButton.ToolTip = status.Network switch
            {
                NetworkKind.Wifi => "Wi-Fi connected",
                NetworkKind.Ethernet => "Ethernet connected",
                _ => "Not connected",
            };
        }

        if (first || status.HasAudio != previous.HasAudio || status.VolumePercent != previous.VolumePercent || status.Muted != previous.Muted)
        {
            VolumeButton.Visibility = status.HasAudio ? Visibility.Visible : Visibility.Collapsed;
            if (status.HasAudio)
            {
                var muted = status.Muted || status.VolumePercent <= 0;
                VolumeMuteMark.Visibility = muted ? Visibility.Visible : Visibility.Collapsed;
                VolumeWaves.Visibility = muted ? Visibility.Collapsed : Visibility.Visible;
                VolumeButton.ToolTip = SystemStatus.DescribeVolume(status.VolumePercent, status.Muted);
            }
        }

        if (first || status.HasBattery != previous.HasBattery || status.BatteryPercent != previous.BatteryPercent
            || status.Charging != previous.Charging || status.OnAcPower != previous.OnAcPower)
        {
            BatteryButton.Visibility = status.HasBattery ? Visibility.Visible : Visibility.Collapsed;
            if (status.HasBattery)
            {
                var percent = SystemStatus.ClampPercent(status.BatteryPercent);
                var low = status.BatteryPercent >= 0 && percent <= 10 && !status.Charging;
                BatteryButton.ToolTip = SystemStatus.DescribeBattery(status.BatteryPercent, status.Charging, status.OnAcPower, true);
                BatteryFill.Visibility = status.Charging ? Visibility.Collapsed : Visibility.Visible;
                BatteryBolt.Visibility = status.Charging ? Visibility.Visible : Visibility.Collapsed;
                BatteryFill.Width = Math.Max(1.6, 17.0 * percent / 100.0);
                BatteryFill.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, low ? "BarDanger" : "BarText");
                BatteryText.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, low ? "BarDanger" : "BarText");
                BatteryText.Text = SystemStatus.FormatBattery(status.BatteryPercent, true);
            }
        }

        _appliedStatus = status;
        _statusApplied = true;
    }

    private void OnAppleClick(object sender, RoutedEventArgs e) => _openLaunchpad();

    private void OnLanguageClick(object sender, RoutedEventArgs e)
    {
        _systemStatus.SwitchInputLanguage(NativeMethods.GetForegroundWindow());

        // The target app applies the change asynchronously; read it back shortly after.
        var settle = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(300),
        };
        settle.Tick += (_, _) =>
        {
            settle.Stop();
            RefreshSystemStatus(readNetwork: false);
        };
        settle.Start();
    }

    private void OnControlCenterClick(object sender, RoutedEventArgs e)
        => ShellLauncher.Launch("ms-settings:", null, null);

    private void OnWifiClick(object sender, RoutedEventArgs e)
        => ShellLauncher.Launch("ms-availablenetworks:", null, null);

    private async void OnBluetoothClick(object sender, RoutedEventArgs e)
        => await LaunchSettings("ms-settings:bluetooth");

    private void OnVolumeClick(object sender, RoutedEventArgs e)
    {
        _systemStatus.ToggleMute();
        RefreshSystemStatus(readNetwork: false);
    }

    private void OnVolumeWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta != 0)
        {
            _systemStatus.StepVolume(e.Delta > 0);
            RefreshSystemStatus(readNetwork: false);
        }

        e.Handled = true;
    }

    private async void OnBatteryClick(object sender, RoutedEventArgs e)
        => await LaunchSettings("ms-settings:powersleep");

    private async Task LaunchSettings(string uri)
    {
        var known = _settingsWindow != nint.Zero && NativeMethods.IsWindow(_settingsWindow) && IsFrameWindow(_settingsWindow)
            ? _settingsWindow
            : nint.Zero;
        var before = CaptureFrameWindows();
        ShellLauncher.Launch(uri, null, null);

        // Settings usually opens behind this non-activating bar, so bring its window forward once
        // it appears: a newly shown ApplicationFrameWindow is the Settings window, and when
        // Settings was already open we reuse the known window (or the one titled "Settings").
        for (var attempt = 0; attempt < 40; attempt++)
        {
            await Task.Delay(150);
            if (_disposed)
            {
                return;
            }

            var hwnd = known != nint.Zero && NativeMethods.IsWindow(known) && NativeMethods.IsWindowVisible(known)
                ? known
                : FindSettingsWindow(before);
            if (hwnd != nint.Zero)
            {
                _settingsWindow = hwnd;
                ShellLauncher.BringToFront(hwnd);
                return;
            }
        }
    }

    private static HashSet<nint> CaptureFrameWindows()
    {
        var handles = new HashSet<nint>();
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (IsFrameWindow(hwnd))
            {
                handles.Add(hwnd);
            }

            return true;
        }, nint.Zero);
        return handles;
    }

    private static bool IsFrameWindow(nint hwnd)
    {
        if (!NativeMethods.IsWindowVisible(hwnd) || NativeMethods.IsCloaked(hwnd))
        {
            return false;
        }

        var name = new StringBuilder(64);
        return NativeMethods.GetClassName(hwnd, name, name.Capacity) > 0
            && string.Equals(name.ToString(), "ApplicationFrameWindow", StringComparison.Ordinal);
    }

    private static string WindowTitle(nint hwnd)
    {
        var title = new StringBuilder(256);
        NativeMethods.GetWindowText(hwnd, title, title.Capacity);
        return title.ToString();
    }

    private static nint FindSettingsWindow(HashSet<nint> before)
    {
        nint byTitle = nint.Zero;
        nint byNew = nint.Zero;
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!IsFrameWindow(hwnd))
            {
                return true;
            }

            if (string.Equals(WindowTitle(hwnd), "Settings", StringComparison.OrdinalIgnoreCase))
            {
                byTitle = hwnd;
            }
            else if (!before.Contains(hwnd) && byNew == nint.Zero)
            {
                byNew = hwnd;
            }

            return true;
        }, nint.Zero);

        return byTitle != nint.Zero ? byTitle : byNew;
    }

    private void UpdateActiveApp()
    {
        _state = TopBar.FromGroups(_tracker.Groups);
        if (_launchpadOpen)
        {
            AppNameText.Text = "Launchpad";
            return;
        }

        if (!_state.HasActiveWindow)
        {
            AppNameText.Text = "Desktop";
            return;
        }

        var group = _tracker.Groups.FirstOrDefault(g => g.ActiveWindow?.Handle == _state.ActiveHandle);
        var entry = FindCatalogEntry(group);

        // The bar shows the app's name only ("Notepad", "Google Chrome"), not the window or
        // tab title ("my.ini - Notepad"). Preferred order: the same catalogue name the dock
        // and Launchpad use, then the executable's friendly name, then the window title.
        AppNameText.Text = ResolveAppName(entry);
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
}
