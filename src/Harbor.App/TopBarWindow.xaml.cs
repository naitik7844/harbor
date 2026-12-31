using System.ComponentModel;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Harbor.App.Dialogs;
using Harbor.App.Interop;
using Harbor.App.MenuBar;
using Harbor.App.Services;
using Harbor.Core;
using Windows.Devices.Radios;

namespace Harbor.App;

/// <summary>
/// macOS-style menu bar at the top of the primary monitor's work area: the animated Harbor Living
/// Orb menu, active app name and its menus on the left; input language, Control Center, Wi-Fi,
/// Bluetooth, volume, battery and date/time on the right. It never activates, so using it keeps
/// the foreground app focused. The background is real acrylic blur tinted for the current Windows
/// theme.
/// </summary>
public partial class TopBarWindow : Window, IDisposable, IPanelActions
{
    public const double BarHeight = 30;
    private const uint WmAppBarCallback = 0x8000 + 0x51;
    private const uint WM_POWERBROADCAST = 0x0218;
    private const uint WM_TIMECHANGE = 0x001E;
    private const uint WM_SETTINGCHANGE = 0x001A;
    private const int PbtApmPowerStatusChange = 0x000A;
    private const int PbtApmBatteryLow = 0x0009;
    private const int PbtApmResumeCritical = 0x0006;
    private const int PbtApmResumeSuspend = 0x0007;
    private const int PbtApmResumeAutomatic = 0x0012;

    // Slow fallbacks behind the event-driven updates: Core Audio callbacks, network events and
    // power broadcasts keep the bar current, these ticks only reconcile what was missed.
    // GetSystemPowerStatus is a cheap kernel read, so the battery (which can climb a percent
    // every few seconds while fast charging) reconciles every 30 s; network every 30 s.
    private const int FallbackIntervalSeconds = 10;
    private const int NetworkFallbackTicks = 3; // 30 s
    private const int PowerFallbackTicks = 3;   // 30 s
    private const int WifiPanelPollTicks = 3;
    private const int BluetoothPanelPollTicks = 5;
    private const int BrightnessPanelPollTicks = 6;
    private const int ConnectAttemptLimit = 14;
    private const double PanelCornerRadius = 16;
    private const int BandRetryTicks = 8; // ~1.2 s of retries while Explorer relocates the taskbar

    private readonly AppCatalogService _catalog;
    private readonly WindowTrackerService _tracker;
    private readonly IconService _icons;
    private readonly ThemeService _theme;
    private readonly Action _openLaunchpad;
    private readonly HarborShellActions _shellActions;
    private readonly DispatcherTimer _clockTimer;
    private readonly DispatcherTimer _bandWatchdog;
    private readonly DispatcherTimer _bandRetryTimer;
    private int _bandRetryTicks;
    private readonly SystemStatusService _systemStatus = new();
    private readonly DispatcherTimer _statusTimer;
    private readonly DispatcherTimer _fallbackTimer;
    private readonly BarMenuPopup _menuPopup;
    private DesktopShellMenu? _desktopMenu;
    private readonly List<(BarMenu Menu, Button Button)> _menuButtons = [];

    // Right-hand panels: one shared popup whose content is swapped when another icon is clicked.
    private readonly RadioService _radios;
    private readonly WifiService _wifi = new();
    private readonly BrightnessService _brightness = new();
    private readonly BarPopup _panelPopup;
    private readonly DispatcherTimer _wifiSettleTimer;
    private readonly DispatcherTimer _connectTimer;
    private readonly DispatcherTimer _brightnessDebounce;
    private SystemPanel? _panelControl;
    private string? _openPanelId;
    private IReadOnlyList<BluetoothDeviceInfo> _bluetoothDevices = [];
    private WifiSnapshot _wifiSnapshot = WifiSnapshot.Empty;
    private int _brightnessValue = -1;
    private int _pendingBrightness = -1;
    private string? _connectingSsid;
    private string? _wifiNotice;
    private bool _wifiLoading;
    private bool _bluetoothLoading;
    private bool _brightnessLoading;
    private bool _radiosReady;
    private int _panelTicks;
    private int _connectAttempts;

    private TopBarState _state = new();
    private SystemStatusSnapshot _appliedStatus = new();
    private IReadOnlyList<BarMenu> _menus = [];
    private string _menuKey = "";
    private string? _openMenuId;
    private nint _settingsWindow;
    private AppBarRegistration? _appBar;
    private HwndSource? _source;
    private RECT _band;
    private uint _taskbarCreatedMessage;
    private bool _bandValid;
    private bool _appBarReleased;
    private bool _statusApplied;
    private int _fallbackTicks;
    private bool _launchpadOpen;
    private bool _disposed;

    public TopBarWindow(
        SettingsStore settingsStore,
        AppCatalogService catalog,
        WindowTrackerService tracker,
        IconService icons,
        ThemeService theme,
        Action openLaunchpad,
        HarborShellActions shellActions)
    {
        _catalog = catalog;
        _tracker = tracker;
        _icons = icons;
        _theme = theme;
        _openLaunchpad = openLaunchpad;
        _shellActions = shellActions;

        InitializeComponent();
        Orb.IsActive = _shellActions.IsTaskbarHidden();
        _menuPopup = new BarMenuPopup(_theme);
        _menuPopup.Dismissed += OnMenuPopupDismissed;
        _panelPopup = new BarPopup(_theme);
        _panelPopup.Dismissed += OnPanelPopupDismissed;
        _panelPopup.PressExempt = IsBarButtonPress;
        _radios = new RadioService(Dispatcher);
        _radios.Changed += OnRadiosChanged;
        _wifiSettleTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1800) };
        _wifiSettleTimer.Tick += OnWifiSettleTick;
        _connectTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(700) };
        _connectTimer.Tick += OnConnectTick;
        _brightnessDebounce = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(70) };
        _brightnessDebounce.Tick += OnBrightnessDebounceTick;
        ApplyTheme();

        _theme.Changed += OnThemeChanged;
        SourceInitialized += OnSourceInitialized;
        Closing += (_, _) => ReleaseAppBar();
        Closed += (_, _) => Dispose();
        _tracker.Changed += OnTrackerChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;

        // Explorer drops every AppBar when it restarts (and broadcasts TaskbarCreated before it is
        // ready to accept registrations again), so a slow watchdog re-reserves the band whenever
        // the work area no longer starts at it.
        _bandWatchdog = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(1500),
        };
        _bandWatchdog.Tick += (_, _) => CheckBand();
        _bandWatchdog.Start();

        // Explorer applies a taskbar location change asynchronously, so after a taskbar toggle
        // re-negotiate the band a few times while it settles (and move the bar to the new band).
        _bandRetryTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(150),
        };
        _bandRetryTimer.Tick += (_, _) => OnBandRetryTick();

        _clockTimer = new DispatcherTimer(DispatcherPriority.Background);
        _clockTimer.Tick += (_, _) => UpdateClock();
        UpdateClock();
        Reposition(force: false);
        UpdateActiveApp();
        RefreshVisibility();

        // The 1 s tick only re-checks the input language (a couple of cheap user32 calls that
        // return early when nothing changed) and feeds the open panel's slow refresh counters.
        _statusTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _statusTimer.Tick += (_, _) => OnStatusTick();
        _statusTimer.Start();

        _fallbackTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(FallbackIntervalSeconds),
        };
        _fallbackTimer.Tick += (_, _) => OnFallbackTick();
        _fallbackTimer.Start();

        _systemStatus.Changed += OnSystemStatusChanged;
        RefreshSystemStatus(StatusRefresh.All);

        // Warm up the radio and brightness readers in the background so the first Control Center
        // opens already knowing the state.
        _ = InitializeRadiosAsync();
        LoadBrightness();
    }

    /// <summary>
    /// True while a bar surface (menu, right-hand panel or Launchpad) is covering the screen.
    /// The traffic-light overlay hides meanwhile so it never floats above an open popup.
    /// </summary>
    public bool IsOverlaySuppressed
        => _launchpadOpen || _openMenuId is not null || _menuPopup.IsOpen || _openPanelId is not null || _panelPopup.IsOpen;

    /// <summary>
    /// Bottom edge of the bar in physical pixels. The AppBar band reserves exactly this strip, so
    /// the work area (and every maximized window) starts here.
    /// </summary>
    public int BarBottomPixels
    {
        get
        {
            if (_bandValid)
            {
                return _band.Bottom;
            }

            var dpi = VisualTreeHelper.GetDpi(this);
            return TopBar.BandPixels(BarHeight, dpi.DpiScaleY);
        }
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

    /// <summary>
    /// The taskbar was shown or hidden: re-negotiate the AppBar band now and for a short while
    /// afterwards, because Explorer applies the taskbar's new position asynchronously. The bar
    /// must end up beneath a visible top-docked taskbar (or back at the top edge when hidden).
    /// </summary>
    public void RefreshBandAfterTaskbarChange()
    {
        if (_disposed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(RefreshBandAfterTaskbarChange);
            return;
        }

        Orb.IsActive = _shellActions.IsTaskbarHidden();
        _bandRetryTicks = 0;
        _bandRetryTimer.Stop();
        Reposition(force: true);
        _bandRetryTimer.Start();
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
            if (target == Visibility.Hidden)
            {
                CloseMenu();
                ClosePanels();
            }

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
        ReleaseAppBar();
        _bandWatchdog.Stop();
        _bandRetryTimer.Stop();
        _clockTimer.Stop();
        _statusTimer.Stop();
        _fallbackTimer.Stop();
        _wifiSettleTimer.Stop();
        _connectTimer.Stop();
        _brightnessDebounce.Stop();
        _systemStatus.Changed -= OnSystemStatusChanged;
        _systemStatus.Dispose();
        _menuPopup.Dismissed -= OnMenuPopupDismissed;
        _menuPopup.Dispose();
        _desktopMenu?.Dispose();
        _desktopMenu = null;
        _panelPopup.Dismissed -= OnPanelPopupDismissed;
        _panelPopup.Dispose();
        _radios.Changed -= OnRadiosChanged;
        _radios.Dispose();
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

        // From here on the bar is a real AppBar: it reserves the top strip so the work area,
        // maximized windows, desktop icons and the Launchpad start below the bar.
        _source = HwndSource.FromHwnd(hwnd);
        _source?.AddHook(WndProc);
        _taskbarCreatedMessage = NativeMethods.RegisterWindowMessage("TaskbarCreated");
        Reposition(force: true);
    }

    private void ReleaseAppBar()
    {
        if (_appBarReleased)
        {
            return;
        }

        _appBarReleased = true;
        if (_source is not null)
        {
            _source.RemoveHook(WndProc);
            _source = null;
        }

        _appBar?.Remove();
        _appBar = null;
        _bandValid = false;
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (msg == (int)WmAppBarCallback)
        {
            if ((uint)wParam == AppBarNative.ABN_POSCHANGED)
            {
                // The shell moved the taskbar or another AppBar took space: negotiate the band again.
                Dispatcher.BeginInvoke(() => Reposition(force: true));
            }

            return nint.Zero;
        }

        if (_taskbarCreatedMessage != 0 && (uint)msg == _taskbarCreatedMessage)
        {
            Dispatcher.BeginInvoke(OnTaskbarCreated);
        }

        if (msg == (int)WM_POWERBROADCAST)
        {
            var reason = (int)wParam;
            if (reason is PbtApmPowerStatusChange or PbtApmBatteryLow or PbtApmResumeSuspend or PbtApmResumeAutomatic or PbtApmResumeCritical)
            {
                Dispatcher.BeginInvoke(OnPowerBroadcast);
            }

            return nint.Zero;
        }

        if (msg == (int)WM_TIMECHANGE)
        {
            // The system clock (manual change, time zone, NTP sync) moved: re-read everything time
            // related instead of waiting for the next minute boundary.
            Dispatcher.BeginInvoke(() =>
            {
                UpdateClock();
                RefreshSystemStatus(StatusRefresh.Power | StatusRefresh.Language);
            });
            return nint.Zero;
        }

        if (msg == (int)WM_SETTINGCHANGE)
        {
            // Accessibility "Animation effects" / contrast can change at any time; the orb re-reads
            // the live SPI value and either resumes or stops on a single still frame.
            Orb.RefreshMotionPreference();
            return nint.Zero;
        }

        return nint.Zero;
    }

    /// <summary>
    /// The battery/AC state, or the whole machine resume, changed: re-read power, audio and
    /// network straight away instead of waiting for the slow fallback tick.
    /// </summary>
    private void OnPowerBroadcast()
    {
        if (_disposed)
        {
            return;
        }

        UpdateClock();
        _radios.RefreshStates();
        RefreshSystemStatus(StatusRefresh.Power | StatusRefresh.Audio | StatusRefresh.Network | StatusRefresh.Language);
    }

    private void OnSystemStatusChanged(StatusRefresh parts)
    {
        if (_disposed)
        {
            return;
        }

        // Core Audio callbacks and NetworkChange events arrive on background threads.
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OnSystemStatusChanged(parts));
            return;
        }

        RefreshSystemStatus(parts);
        if ((parts & StatusRefresh.Network) != 0
            && _openPanelId is PanelIds.Wifi or PanelIds.ControlCenter
            && _radios.WifiState == RadioState.On)
        {
            // A network change (connect/disconnect/roam) moved the Wi-Fi panel's ground truth too.
            LoadWifiState(scan: false);
        }
    }

    private void OnTaskbarCreated()
    {
        if (_disposed)
        {
            return;
        }

        // Explorer restarted and forgot every AppBar: register again and re-reserve the band.
        ReclaimBand();
    }

    private void ReclaimBand()
    {
        if (_disposed)
        {
            return;
        }

        _appBar?.Reset();
        _bandValid = false;
        Reposition(force: true);
    }

    /// <summary>
    /// Re-reserve the band if the shell stopped honoring it (Explorer restart, another AppBar
    /// moved above Harbor, a display change). Does nothing while the work area starts at the band.
    /// </summary>
    private void CheckBand()
    {
        if (_disposed || !_bandValid)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1;
        var workArea = SystemParameters.WorkArea;
        var heightPx = TopBar.BandPixels(BarHeight, scaleY);
        // Only the top edge belongs to the menu bar: the Dock's side AppBars legitimately move
        // the work area's left/right edges inward, so checking those would cause needless
        // AppBar re-registrations (and fight the Dock for the work area) every watchdog tick.
        var reserved = _band.Bottom - _band.Top == heightPx
            && Math.Abs(workArea.Top * scaleY - _band.Bottom) <= 1.5;
        if (!reserved)
        {
            ReclaimBand();
        }
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (!_disposed)
        {
            Reposition(force: true);
        }
    }

    private void OnThemeChanged()
    {
        if (_disposed)
        {
            return;
        }

        ApplyTheme();
        RefreshSystemStatus(StatusRefresh.Language);
        _panelControl?.ApplyTheme(_theme.Palette);
        RefreshPanels();
    }

    private void ApplyTheme()
    {
        var palette = _theme.Palette;
        Orb.IsLightTheme = palette.Theme == AppTheme.Light;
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

        Dispatcher.BeginInvoke(() => Reposition(force: false));
    }

    /// <summary>
    /// Registers/reserves the top band as an AppBar and places the bar window on it. The band is
    /// the full width of the primary monitor, <see cref="BarHeight"/> DIP tall at the current
    /// display scale, and starts at the top of the monitor — unless a visible top-docked taskbar
    /// occupies the top, in which case the band starts directly beneath it.
    /// </summary>
    private void Reposition(bool force)
    {
        if (_disposed)
        {
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1;
        var monitor = NativeMethods.GetPrimaryMonitorBounds();

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero)
        {
            // No handle yet (constructor): sit on the top edge; SourceInitialized reserves the band.
            Left = monitor.Left / scaleX;
            Top = monitor.Top / scaleY;
            Width = Math.Max(320, (monitor.Right - monitor.Left) / scaleX);
            Height = BarHeight;
            return;
        }

        var heightPx = TopBar.BandPixels(BarHeight, scaleY);
        var workArea = SystemParameters.WorkArea;
        var requestedTop = Math.Max(monitor.Top, VisibleTopTaskbarBottom(monitor));

        // Our own SETPOS changes the work area; when the work area already starts below the band
        // we reserved (and nothing else asked for a re-negotiation) there is nothing to re-query.
        // Side AppBars (the left/right Dock) can narrow the work area horizontally, which is fine.
        var workAreaMatches = _bandValid
            && _band.Bottom - _band.Top == heightPx
            && Math.Abs(workArea.Top * scaleY - _band.Bottom) <= 1.5;

        if (force || !workAreaMatches || !_bandValid || _band.Top < requestedTop)
        {
            _appBar ??= new AppBarRegistration(hwnd, WmAppBarCallback);
            _band = _appBar.ReserveTopBand(monitor.Left, requestedTop, monitor.Right, heightPx);
            _bandValid = true;
        }

        var left = _band.Left / scaleX;
        var top = _band.Top / scaleY;
        var width = Math.Max(320, (_band.Right - _band.Left) / scaleX);
        if (Math.Abs(Left - left) > 0.01)
        {
            Left = left;
        }

        if (Math.Abs(Top - top) > 0.01)
        {
            Top = top;
        }

        if (Math.Abs(Width - width) > 0.01)
        {
            Width = width;
        }

        if (Math.Abs(Height - BarHeight) > 0.01)
        {
            Height = BarHeight;
        }

        // Window.Left/Top can get out of sync with the real HWND position (for example after the
        // shell relocates the taskbar and pushes the AppBar band down): verify the actual window
        // rectangle and move it natively in physical pixels so the bar never covers the taskbar.
        if (NativeMethods.GetWindowRect(hwnd, out var actual)
            && (Math.Abs(actual.Left - _band.Left) > 1
                || Math.Abs(actual.Top - _band.Top) > 1
                || Math.Abs(actual.Right - _band.Right) > 1
                || Math.Abs(actual.Bottom - _band.Bottom) > 1))
        {
            NativeMethods.SetWindowPos(
                hwnd,
                nint.Zero,
                _band.Left,
                _band.Top,
                Math.Max(1, _band.Right - _band.Left),
                Math.Max(1, _band.Bottom - _band.Top),
                NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }
    }

    private void OnBandRetryTick()
    {
        if (_disposed)
        {
            _bandRetryTimer.Stop();
            return;
        }

        Reposition(force: true);
        _bandRetryTicks++;
        if (_bandRetryTicks >= BandRetryTicks)
        {
            _bandRetryTimer.Stop();
        }
    }

    /// <summary>
    /// Bottom edge (physical pixels) of a visible top-docked primary taskbar, or the monitor top
    /// when there is none. Used as a floor for Harbor's band so Explorer's asynchronous taskbar
    /// relocation can never leave the bar on top of the taskbar.
    /// </summary>
    private static int VisibleTopTaskbarBottom(RECT monitor)
    {
        var tray = NativeMethods.FindWindow("Shell_TrayWnd", null);
        if (tray == nint.Zero || !NativeMethods.IsWindowVisible(tray))
        {
            return monitor.Top;
        }

        if (!NativeMethods.GetWindowRect(tray, out var rect))
        {
            return monitor.Top;
        }

        var topDocked = rect.Top <= monitor.Top + 1
            && rect.Bottom > rect.Top
            && rect.Bottom < monitor.Top + ((monitor.Bottom - monitor.Top) / 2)
            && rect.Left <= monitor.Left + 1
            && rect.Right >= monitor.Right - 1;
        return topDocked ? rect.Bottom : monitor.Top;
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
        // indicator straight away instead of waiting for the next tick.
        RefreshSystemStatus(StatusRefresh.Language);
    }

    /// <summary>1 s light tick: input language changes and slow panel refreshes while a panel is open.</summary>
    private void OnStatusTick()
    {
        if (_disposed)
        {
            return;
        }

        if (_launchpadOpen)
        {
            // Launchpad activates itself, so keep the bar above it while it is open.
            EnsureOnTop();
        }

        RefreshSystemStatus(StatusRefresh.Language);
        OnPanelTick();
    }

    /// <summary>
    /// 10 s fallback tick. Volume/mute, network, radio and power changes are event-driven, so this
    /// only reconciles: audio every tick, network and battery/AC every 30 s.
    /// </summary>
    private void OnFallbackTick()
    {
        if (_disposed)
        {
            return;
        }

        _fallbackTicks++;
        var parts = StatusRefresh.Audio;
        if (_fallbackTicks % NetworkFallbackTicks == 0)
        {
            parts |= StatusRefresh.Network;
            _radios.RefreshStates();
        }

        if (_fallbackTicks % PowerFallbackTicks == 0)
        {
            parts |= StatusRefresh.Power;
        }

        RefreshSystemStatus(parts);
    }

    private void RefreshSystemStatus(StatusRefresh parts)
    {
        if (_disposed)
        {
            return;
        }

        ApplySystemStatus(_systemStatus.Refresh(NativeMethods.GetForegroundWindow(), parts));
    }

    private void ApplySystemStatus(SystemStatusSnapshot status)
    {
        var previous = _appliedStatus;
        var first = !_statusApplied;
        var changed = first || status != previous;

        // Publish the new snapshot before refreshing the derived indicators: UpdateConnectivityIndicators
        // and the panels read _appliedStatus, and must never see last tick's value.
        _appliedStatus = status;
        _statusApplied = true;

        if (first || !string.Equals(status.InputLanguage, previous.InputLanguage, StringComparison.Ordinal))
        {
            LanguageText.Text = status.InputLanguage;
            LanguageButton.Visibility = status.InputLanguage.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            LanguageButton.ToolTip = SystemStatus.DescribeInputLanguage(status.InputLanguage, _systemStatus.CanSwitchInputLanguage);
        }

        if (first || status.Network != previous.Network)
        {
            UpdateConnectivityIndicators();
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

        if (changed)
        {
            RefreshPanels();
        }
    }

    // ---------------------------------------------------------------------------------------
    // Menu bar menus: Harbor orb menu, live Win32 menus or curated menus for the active app.
    // ---------------------------------------------------------------------------------------

    private IReadOnlyList<BarMenuItem> BuildOrbMenuItems()
        => HarborMenuBuilder.Build(
            _theme,
            () => AboutDialog.Show(_theme),
            _openLaunchpad,
            LaunchSettings,
            OpenTaskManager,
            _shellActions).Items;

    private void OnOrbClick(object sender, RoutedEventArgs e)
    {
        Orb.Pulse();
        if (_openMenuId == HarborMenuBuilder.MenuId && _menuPopup.IsOpen)
        {
            CloseMenu();
            return;
        }

        OpenMenu(HarborMenuBuilder.MenuId, OrbButton, BuildOrbMenuItems);
    }

    private void OnOrbHover(object sender, MouseEventArgs e)
    {
        if (_openMenuId is not null && _openMenuId != HarborMenuBuilder.MenuId)
        {
            OpenMenu(HarborMenuBuilder.MenuId, OrbButton, BuildOrbMenuItems);
        }
    }

    private void UpdateActiveApp()
    {
        _state = TopBar.FromGroups(_tracker.Groups);
        if (_launchpadOpen)
        {
            AppNameText.Text = "Launchpad";
            ApplyMenus("launchpad", nint.Zero, "Launchpad");
            return;
        }

        if (!_state.HasActiveWindow)
        {
            // With no app window in front the shell itself (File Explorer) owns the desktop; the
            // Desktop menu beside it holds the real desktop commands.
            AppNameText.Text = "File Explorer";
            ApplyMenus("desktop", nint.Zero, "Desktop");
            return;
        }

        var group = _tracker.Groups.FirstOrDefault(g => g.ActiveWindow?.Handle == _state.ActiveHandle);
        var entry = FindCatalogEntry(group);

        // The bar shows the app's name only ("Notepad", "Google Chrome"), not the window or
        // tab title ("my.ini - Notepad"). Preferred order: the same catalogue name the dock
        // and Launchpad use, then the executable's friendly name, then the window title.
        var name = ResolveAppName(entry);
        AppNameText.Text = name;
        ApplyMenus($"win:{_state.ActiveHandle}", _state.ActiveHandle, name);
    }

    private void ApplyMenus(string key, nint hwnd, string appName)
    {
        if (_menuKey == key)
        {
            return;
        }

        _menuKey = key;
        CloseMenu();
        ClosePanels();
        if (key == "desktop")
        {
            // The desktop has no window to read menus from; its one menu is the real shell
            // desktop menu, loaded when it opens (or a minimal real fallback if Explorer's
            // shell view is unavailable).
            _menus = [new BarMenu { Id = DesktopShellMenu.MenuId, Title = "Desktop" }];
        }
        else
        {
            _menus = hwnd == nint.Zero ? [] : BuildMenus(hwnd, appName);
        }

        BuildMenuButtons();
    }

    private IReadOnlyList<BarMenu> BuildMenus(nint hwnd, string appName)
    {
        // Classic Win32 menus are shown as they are, with their real commands and states.
        var live = LiveMenuReader.TryRead(hwnd);
        if (live is { Count: > 0 })
        {
            return live;
        }

        // Apps that draw their own title bar keep no HMENU, so map them to verified shortcuts.
        var window = FindWindowInfo(hwnd);
        var profile = AppMenuProfiles.Resolve(
            window?.ExecutablePath,
            window?.ProcessName,
            window?.ClassName,
            appName);
        return CuratedMenus.Build(profile, hwnd, appName, () => AboutDialog.Show(_theme));
    }

    private WindowInfo? FindWindowInfo(nint hwnd)
    {
        foreach (var group in _tracker.Groups)
        {
            foreach (var window in group.Windows)
            {
                if (window.Handle == hwnd)
                {
                    return window;
                }
            }
        }

        return null;
    }

    private void BuildMenuButtons()
    {
        AppMenusPanel.Children.Clear();
        _menuButtons.Clear();
        foreach (var menu in _menus)
        {
            var item = menu;
            var button = new Button
            {
                Style = (Style)FindResource("BarMenuButton"),
                Content = item.Title,
            };
            button.Click += (_, _) => OnAppMenuClick(item, button);
            button.MouseEnter += (_, _) => OnAppMenuHover(item, button);
            _menuButtons.Add((item, button));
            AppMenusPanel.Children.Add(button);
        }
    }

    private void OnAppMenuClick(BarMenu menu, Button button)
    {
        if (_openMenuId == menu.Id && _menuPopup.IsOpen)
        {
            CloseMenu();
            return;
        }

        OpenMenu(menu.Id, button, () => FreshItems(menu));
    }

    private void OnAppMenuHover(BarMenu menu, Button button)
    {
        if (_openMenuId is not null && _openMenuId != menu.Id)
        {
            OpenMenu(menu.Id, button, () => FreshItems(menu));
        }
    }

    private IReadOnlyList<BarMenuItem> FreshItems(BarMenu menu)
    {
        if (menu.Id == DesktopShellMenu.MenuId)
        {
            return BuildDesktopMenuItems();
        }

        if (menu.IsLive && _state.HasActiveWindow)
        {
            // Re-read at open time so checkmarks and enabled states reflect the app right now.
            var live = LiveMenuReader.TryRead(_state.ActiveHandle);
            var fresh = live?.FirstOrDefault(m => m.Id == menu.Id);
            if (fresh is not null)
            {
                return fresh.Items;
            }
        }

        return menu.Items;
    }

    private IReadOnlyList<BarMenuItem> BuildDesktopMenuItems()
    {
        // Reconnect every time the menu opens: view modes and Paste state are re-read from the
        // shell, and a restarted Explorer is picked up without any cached COM state.
        var shellMenu = DesktopShellMenu.TryCreate();
        _desktopMenu?.Dispose();
        _desktopMenu = shellMenu;
        if (shellMenu is not null)
        {
            var items = shellMenu.BuildItems();
            if (items.Count > 0)
            {
                return items;
            }
        }

        // Explorer's desktop view or its context menu is not available (for example while the
        // shell restarts or is replacing its desktop process). Keep the menu useful with real
        // commands instead of showing an empty or fabricated menu.
        return
        [
            BarMenuItem.Command("Refresh", () =>
            {
                if (_desktopMenu?.Refresh() != true)
                {
                    DesktopShellMenu.TryRefreshDesktop();
                }
            }),
            BarMenuItem.Separator(),
            BarMenuItem.Command("Open File Explorer", () => ShellLauncher.Launch(ShellLauncher.WindowsTool("explorer.exe"), null, null)),
            BarMenuItem.Separator(),
            BarMenuItem.Command("About Harbor", () => AboutDialog.Show(_theme)),
        ];
    }

    private void OpenMenu(string id, Button anchor, Func<IReadOnlyList<BarMenuItem>> itemsProvider)
    {
        var items = itemsProvider();
        if (items.Count == 0)
        {
            return;
        }

        ClosePanels();
        _openMenuId = id;
        SetOpenButton(id);
        _menuPopup.Open(items, anchor, PopupAlign.Left, offsetX: 0, offsetY: 0, minWidth: 212);
    }

    private void CloseMenu()
    {
        _openMenuId = null;
        SetOpenButton(null);
        if (_menuPopup.IsOpen)
        {
            _menuPopup.Dismiss();
        }
    }

    private void OnMenuPopupDismissed()
    {
        _openMenuId = null;
        SetOpenButton(null);
    }

    private void SetOpenButton(string? id)
    {
        OrbButton.Tag = id == HarborMenuBuilder.MenuId ? "Open" : null;
        foreach (var (menu, button) in _menuButtons)
        {
            button.Tag = menu.Id == id ? "Open" : null;
        }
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

    // ---------------------------------------------------------------------------------------
    // Right-side indicators.
    // ---------------------------------------------------------------------------------------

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
            RefreshSystemStatus(StatusRefresh.Language);
        };
        settle.Start();
    }

    private void OnControlCenterClick(object sender, RoutedEventArgs e)
        => TogglePanel(PanelIds.ControlCenter, ControlCenterButton);

    private void OnWifiClick(object sender, RoutedEventArgs e)
        => TogglePanel(PanelIds.Wifi, WifiButton);

    private void OnBluetoothClick(object sender, RoutedEventArgs e)
        => TogglePanel(PanelIds.Bluetooth, BluetoothButton);

    private void OnVolumeClick(object sender, RoutedEventArgs e)
        => TogglePanel(PanelIds.Volume, VolumeButton);

    private void OnVolumeWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Delta != 0)
        {
            _systemStatus.StepVolume(e.Delta > 0);
            RefreshSystemStatus(StatusRefresh.Audio);
        }

        e.Handled = true;
    }

    private void OnBatteryClick(object sender, RoutedEventArgs e)
        => TogglePanel(PanelIds.Battery, BatteryButton);

    /// <summary>Updates the Wi-Fi and Bluetooth bar icons from the network state and radios.</summary>
    private void UpdateConnectivityIndicators()
    {
        if (_disposed)
        {
            return;
        }

        var wifiOff = _radios.WifiState is RadioState.Off or RadioState.Disabled;
        WifiSlash.Visibility = wifiOff || _appliedStatus.Network == NetworkKind.None
            ? Visibility.Visible
            : Visibility.Collapsed;
        WifiButton.Opacity = wifiOff ? 0.55 : 1;
        WifiButton.ToolTip = wifiOff
            ? "Wi-Fi is off - click to open Wi-Fi"
            : _appliedStatus.Network switch
            {
                NetworkKind.Wifi => "Wi-Fi connected - click to open Wi-Fi",
                NetworkKind.Ethernet => "Ethernet connected - click to open Wi-Fi",
                _ => "Not connected - click to open Wi-Fi",
            };

        var bluetoothOff = _radios.BluetoothState is RadioState.Off or RadioState.Disabled;
        BluetoothSlash.Visibility = bluetoothOff ? Visibility.Visible : Visibility.Collapsed;
        BluetoothButton.Opacity = bluetoothOff ? 0.55 : 1;
        BluetoothButton.ToolTip = bluetoothOff
            ? "Bluetooth is off - click to open Bluetooth"
            : "Bluetooth is on - click to open Bluetooth";
    }

    // ---------------------------------------------------------------------------------------
    // Right-hand panels (Control Center, Wi-Fi, Bluetooth, Sound, Battery).
    // ---------------------------------------------------------------------------------------

    private async Task InitializeRadiosAsync()
    {
        var ready = await _radios.EnsureReadyAsync();
        if (_disposed)
        {
            return;
        }

        _radiosReady = ready;
        UpdateConnectivityIndicators();
        RefreshPanels();
    }

    private void OnRadiosChanged()
    {
        if (_disposed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(OnRadiosChanged);
            return;
        }

        UpdateConnectivityIndicators();

        if (_openPanelId is PanelIds.Wifi or PanelIds.ControlCenter)
        {
            if (_radios.WifiState == RadioState.On)
            {
                LoadWifiState(scan: _openPanelId == PanelIds.Wifi);
            }
            else
            {
                _connectingSsid = null;
                _wifiNotice = null;
                _connectAttempts = 0;
                _connectTimer.Stop();
            }
        }

        if (_openPanelId is PanelIds.Bluetooth or PanelIds.ControlCenter && _radios.BluetoothState == RadioState.On)
        {
            LoadBluetoothDevices();
        }

        RefreshPanels();
    }

    private void TogglePanel(string id, Button anchor)
    {
        if (_openPanelId == id && _panelPopup.IsOpen)
        {
            ClosePanels();
            return;
        }

        ShowPanel(id, anchor);
    }

    /// <summary>
    /// True when a screen-pixel point lies on one of the bar's own buttons. Panels use this as a
    /// press exemption so that clicking another right-hand icon switches the open panel (through
    /// that button's Click handler) instead of dismissing the popup before the click arrives.
    /// </summary>
    private bool IsBarButtonPress(Point screenPixels)
    {
        if (!Bar.IsLoaded || !Bar.IsVisible)
        {
            return false;
        }

        var local = Bar.PointFromScreen(screenPixels);
        if (local.X < 0 || local.Y < 0 || local.X > Bar.ActualWidth || local.Y > Bar.ActualHeight)
        {
            return false;
        }

        for (var hit = Bar.InputHitTest(local) as DependencyObject; hit is not null;)
        {
            if (hit is ButtonBase)
            {
                return true;
            }

            hit = hit is Visual ? VisualTreeHelper.GetParent(hit) : LogicalTreeHelper.GetParent(hit);
        }

        return false;
    }

    private static Button? FindPanelButton(string id, Button controlCenter, Button wifi, Button bluetooth, Button volume, Button battery)
        => id switch
        {
            PanelIds.ControlCenter => controlCenter,
            PanelIds.Wifi => wifi,
            PanelIds.Bluetooth => bluetooth,
            PanelIds.Volume => volume,
            PanelIds.Battery => battery,
            _ => null,
        };

    private void ShowPanel(string id, Button anchor)
    {
        if (_disposed)
        {
            return;
        }

        CloseMenu();

        // The panel may already be fading out (e.g. a press landed on a different bar button):
        // keep it on screen while the new content loads so the dismissal cannot complete midway
        // and clear the state that is being set up below.
        _panelPopup.Hold();

        SystemPanel panel;
        if (_openPanelId == id && _panelControl is not null)
        {
            panel = _panelControl;
        }
        else
        {
            panel = id switch
            {
                PanelIds.Wifi => new WifiPanel(_theme, this),
                PanelIds.Bluetooth => new BluetoothPanel(_theme, this),
                PanelIds.Volume => new VolumePanel(_theme, this),
                PanelIds.Battery => new BatteryPanel(_theme, this),
                _ => new ControlCenterPanel(_theme, this),
            };
            panel.ApplyTheme(_theme.Palette);
            _panelControl = panel;
            _panelPopup.SetContent(panel, PanelCornerRadius);
        }

        _openPanelId = id;
        _panelTicks = 0;
        SetPanelButton(id);

        // Fill the panel with the latest known state before it appears so there is no empty flash;
        // the background readers refresh it again as soon as they answer.
        EnsurePanelData(id);
        panel.Update(BuildPanelState());

        _panelPopup.ShowFor(anchor, PopupAlign.Right, offsetX: 0, offsetY: 1, animate: true);
    }

    private void ClosePanels()
    {
        _openPanelId = null;
        SetPanelButton(null);
        if (_panelPopup.IsOpen)
        {
            _panelPopup.Dismiss();
        }
    }

    private void OnPanelPopupDismissed()
    {
        _openPanelId = null;
        SetPanelButton(null);
    }

    private void SetPanelButton(string? id)
    {
        ControlCenterButton.Tag = id == PanelIds.ControlCenter ? "Open" : null;
        WifiButton.Tag = id == PanelIds.Wifi ? "Open" : null;
        BluetoothButton.Tag = id == PanelIds.Bluetooth ? "Open" : null;
        VolumeButton.Tag = id == PanelIds.Volume ? "Open" : null;
        BatteryButton.Tag = id == PanelIds.Battery ? "Open" : null;
    }

    private void EnsurePanelData(string id)
    {
        if (!_radiosReady)
        {
            _ = InitializeRadiosAsync();
        }

        switch (id)
        {
            case PanelIds.ControlCenter:
                LoadWifiState(scan: false);
                LoadBluetoothDevices();
                if (_brightnessValue < 0)
                {
                    LoadBrightness();
                }

                break;
            case PanelIds.Wifi:
                LoadWifiState(scan: true);
                break;
            case PanelIds.Bluetooth:
                LoadBluetoothDevices();
                break;
        }
    }

    /// <summary>Periodic re-reads while a panel stays open (each second, staggered per data source).</summary>
    private void OnPanelTick()
    {
        if (_openPanelId is null || _disposed)
        {
            return;
        }

        _panelTicks++;
        if (_openPanelId is PanelIds.Wifi or PanelIds.ControlCenter && _panelTicks % WifiPanelPollTicks == 0)
        {
            LoadWifiState(scan: false);
        }

        if (_openPanelId is PanelIds.Bluetooth or PanelIds.ControlCenter && _panelTicks % BluetoothPanelPollTicks == 0)
        {
            LoadBluetoothDevices();
        }

        if (_openPanelId == PanelIds.ControlCenter && _panelTicks % BrightnessPanelPollTicks == 0)
        {
            LoadBrightness();
        }
    }

    private PanelState BuildPanelState() => new()
    {
        Status = _appliedStatus,
        Theme = _theme.Palette.Theme,
        WifiRadio = _radios.WifiState,
        BluetoothRadio = _radios.BluetoothState,
        RadiosAvailable = _radios.IsAvailable,
        Wifi = _wifiSnapshot,
        BluetoothDevices = _bluetoothDevices,
        Brightness = _brightnessValue,
        ConnectingSsid = _connectingSsid,
        WifiNotice = _wifiNotice,
    };

    private void RefreshPanels()
    {
        if (_disposed || _panelControl is null)
        {
            return;
        }

        _panelControl.Update(BuildPanelState());
        _panelPopup.Refit();
    }

    private async void LoadWifiState(bool scan)
    {
        if (_wifiLoading || _radios.WifiState is RadioState.Off or RadioState.Disabled)
        {
            return;
        }

        _wifiLoading = true;
        try
        {
            if (scan)
            {
                _wifi.RequestScan();
                StartWifiSettleTimer();
            }

            var snapshot = await Task.Run(_wifi.Read);
            if (_disposed)
            {
                return;
            }

            _wifiSnapshot = snapshot;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not refresh Wi-Fi networks", ex);
        }
        finally
        {
            _wifiLoading = false;
        }

        if (!_disposed)
        {
            RefreshPanels();
        }
    }

    private void StartWifiSettleTimer()
    {
        _wifiSettleTimer.Stop();
        _wifiSettleTimer.Start();
    }

    private void OnWifiSettleTick(object? sender, EventArgs e)
    {
        _wifiSettleTimer.Stop();
        if (_disposed)
        {
            return;
        }

        // A scan takes a moment to return results; read the list once more when it has settled.
        if (_openPanelId is PanelIds.Wifi or PanelIds.ControlCenter && _radios.WifiState == RadioState.On)
        {
            LoadWifiState(scan: false);
        }
    }

    private async void LoadBluetoothDevices()
    {
        if (_bluetoothLoading || _radios.BluetoothState is RadioState.Off or RadioState.Disabled)
        {
            return;
        }

        _bluetoothLoading = true;
        try
        {
            var devices = await BluetoothService.GetPairedDevicesAsync();
            if (_disposed)
            {
                return;
            }

            _bluetoothDevices = devices;
        }
        catch (Exception ex)
        {
            Log.Warn("Could not refresh Bluetooth devices", ex);
        }
        finally
        {
            _bluetoothLoading = false;
        }

        if (!_disposed)
        {
            RefreshPanels();
        }
    }

    private async void LoadBrightness()
    {
        if (_brightnessLoading)
        {
            return;
        }

        _brightnessLoading = true;
        try
        {
            var value = await Task.Run(_brightness.Read);
            if (_disposed)
            {
                return;
            }

            if (value >= 0)
            {
                _brightnessValue = value;
            }
        }
        catch (Exception)
        {
            // No adjustable display.
        }
        finally
        {
            _brightnessLoading = false;
        }

        if (!_disposed && _openPanelId == PanelIds.ControlCenter)
        {
            RefreshPanels();
        }
    }

    private void OnConnectTick(object? sender, EventArgs e)
    {
        if (_disposed || _connectingSsid is null)
        {
            _connectTimer.Stop();
            return;
        }

        _connectAttempts++;
        if (_radios.WifiState != RadioState.On || _connectAttempts > ConnectAttemptLimit)
        {
            _wifiNotice = $"Couldn't connect to {_connectingSsid}";
            _connectingSsid = null;
            _connectAttempts = 0;
            _connectTimer.Stop();
            RefreshPanels();
            return;
        }

        _ = CheckConnectAsync();
    }

    private async Task CheckConnectAsync()
    {
        var target = _connectingSsid;
        if (target is null || _wifiLoading)
        {
            return;
        }

        try
        {
            var snapshot = await Task.Run(_wifi.Read);
            if (_disposed || !string.Equals(_connectingSsid, target, StringComparison.Ordinal))
            {
                return;
            }

            _wifiSnapshot = snapshot;
            if (snapshot.Connected && string.Equals(snapshot.Ssid, target, StringComparison.Ordinal))
            {
                _connectingSsid = null;
                _connectAttempts = 0;
                _connectTimer.Stop();
            }

            RefreshPanels();
        }
        catch (Exception)
        {
            // Keep polling until the attempt limit.
        }
    }

    private async void OnBrightnessDebounceTick(object? sender, EventArgs e)
    {
        _brightnessDebounce.Stop();
        var value = _pendingBrightness;
        _pendingBrightness = -1;
        if (_disposed || value < 0)
        {
            return;
        }

        try
        {
            var ok = await Task.Run(() => _brightness.Set(value));
            if (!ok)
            {
                Log.Warn("The display brightness change was not applied");
            }
        }
        catch (Exception ex)
        {
            Log.Warn("Could not change display brightness", ex);
        }
    }

    // IPanelActions: the callbacks the right-hand panels use.

    async void IPanelActions.ToggleRadio(RadioKind kind, bool on)
    {
        if (kind == RadioKind.WiFi)
        {
            _wifiNotice = null;
        }

        var ok = await _radios.SetStateAsync(kind, on);
        if (_disposed)
        {
            return;
        }

        if (!ok)
        {
            Log.Warn($"Windows did not allow switching {kind} {(on ? "on" : "off")}");
        }

        _radios.RefreshStates();
        UpdateConnectivityIndicators();
        RefreshPanels();
    }

    void IPanelActions.OpenPanel(string panelId)
    {
        var button = FindPanelButton(panelId, ControlCenterButton, WifiButton, BluetoothButton, VolumeButton, BatteryButton);
        if (button is not null)
        {
            ShowPanel(panelId, button);
        }
    }

    void IPanelActions.ConnectWifi(WifiNetworkInfo network)
    {
        _wifiNotice = null;
        if (!network.HasProfile || string.IsNullOrWhiteSpace(network.ProfileName))
        {
            // Joining a new network needs the Windows flyout to ask for the password / accept terms.
            ClosePanels();
            ShellLauncher.Launch("ms-availablenetworks:", null, null);
            return;
        }

        if (network.Connected)
        {
            return;
        }

        if (!_wifi.Connect(network.ProfileName))
        {
            _wifiNotice = $"Couldn't connect to {network.Ssid}";
            _connectingSsid = null;
            RefreshPanels();
            return;
        }

        _connectingSsid = network.Ssid;
        _connectAttempts = 0;
        _connectTimer.Stop();
        _connectTimer.Start();
        RefreshPanels();
    }

    void IPanelActions.OpenNetworkFlyout()
    {
        ClosePanels();
        ShellLauncher.Launch("ms-availablenetworks:", null, null);
    }

    void IPanelActions.OpenUri(string uri)
    {
        ClosePanels();
        if (uri.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase))
        {
            _ = LaunchSettings(uri);
        }
        else
        {
            ShellLauncher.Launch(uri, null, null);
        }
    }

    void IPanelActions.SetVolume(int percent)
    {
        _systemStatus.SetVolume(percent);
        RefreshSystemStatus(StatusRefresh.Audio);
    }

    void IPanelActions.ToggleMute()
    {
        _systemStatus.ToggleMute();
        RefreshSystemStatus(StatusRefresh.Audio);
    }

    void IPanelActions.SetBrightness(int percent)
    {
        percent = Math.Clamp(percent, 0, 100);
        _brightnessValue = percent;
        _pendingBrightness = percent;
        _brightnessDebounce.Stop();
        _brightnessDebounce.Start();
    }

    void IPanelActions.ToggleAppearance() => _shellActions.ToggleAppearance();

    /// <summary>Open Task Manager and bring it forward (it would otherwise open behind the active app).</summary>
    private async Task OpenTaskManager()
    {
        var existing = NativeMethods.FindWindow("TaskManagerWindow", null);
        if (existing != nint.Zero)
        {
            ShellLauncher.BringToFront(existing);
            return;
        }

        ShellLauncher.Launch(ShellLauncher.SystemTool("taskmgr.exe"), null, null);
        for (var attempt = 0; attempt < 30; attempt++)
        {
            await Task.Delay(150);
            if (_disposed)
            {
                return;
            }

            var hwnd = NativeMethods.FindWindow("TaskManagerWindow", null);
            if (hwnd != nint.Zero)
            {
                ShellLauncher.BringToFront(hwnd);
                return;
            }
        }
    }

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
}
