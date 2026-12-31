using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Harbor.App.Controls;
using Harbor.App.Dialogs;
using Harbor.App.Interop;
using Harbor.App.Services;
using Harbor.Core;

namespace Harbor.App;

public partial class DockWindow : Window, IDisposable
{
    // The layered window is transparent except for the pill, the icons (including the room they
    // need when magnified) and the soft shadow ring around the pill; WM_NCHITTEST lets the mouse
    // pass through every non-interactive pixel so the Dock never swallows clicks meant for the
    // window underneath.
    private const double ShadowSide = 16;
    private const double ShadowBottom = 16;
    private const double TopPad = 2;
    private const double DotZone = 5;
    private const double BottomPad = 2;
    private const double TopSpare = 2;
    private const double TooltipRoom = 34;
    private const string FinderKey = "__finder__";
    private const string LauncherKey = "__launcher__";
    private const string TrashKey = "__trash__";
    private const string ExplorerPinId = "builtin:explorer";
    private const double TooltipArrowWidth = 9;
    private const double TooltipArrowHeight = 5;
    private const double TooltipGap = 4;
    private const double TooltipEdge = 4;
    private const double SideTooltipRoom = 250;
    private const double DragRemoveDistance = 46;
    private const int AutoHideDelayMs = 450;
    private const uint WmAppBarCallback = 0x8000 + 0x52;

    private readonly SettingsStore _settingsStore;
    private readonly AppCatalogService _catalog;
    private readonly WindowTrackerService _tracker;
    private readonly IconService _icons;
    private readonly ThemeService _theme;
    private readonly Action _openLaunchpad;
    private readonly Func<bool> _getStartWithWindows;
    private readonly Action<bool> _setStartWithWindows;
    private readonly List<DockItem> _items = [];
    private readonly DockBackdrop _backdrop;
    private readonly ImageBrush _blurBrush;
    private readonly DropShadowEffect _shadowEffect;
    private readonly DispatcherTimer _tooltipTimer;
    private readonly DispatcherTimer _trashTimer;
    private readonly DispatcherTimer _autoHideTimer;
    private readonly DispatcherTimer _bandWatchdog;

    private HwndSource? _source;
    private AppBarRegistration? _appBar;
    private RECT _appBarBand;
    private uint _taskbarCreatedMessage;
    private uint _appBarEdge = uint.MaxValue;
    private int _appBarThickness;
    private bool _appBarHasBand;
    private bool _appBarStale;
    private MenuItem? _startWithWindowsItem;
    private double[] _currentScales = [];
    private double[] _targetScales = [];
    private double _pillX;
    private double _pillY;
    private double _pillW;
    private double _pillH;
    private double _maxPillW;
    private double _maxPillH;
    private double _backdropCaptureWidthDip;
    private double _backdropCaptureHeightDip;
    private DockItemElement? _hoveredElement;
    private int _tooltipIndex = -1;
    private int _bounceChildIndex = -1;
    private double _bounceStartSeconds;
    private double _lastFrameSeconds = double.NaN;
    private bool _trashFull;
    private bool _animating;
    private bool _suppressed;
    private bool _disposed;
    private DockItem? _dragItem;
    private DockItemElement? _dragElement;
    private List<DockItem>? _dragOriginalOrder;
    private double _dragGrabOffsetMain;
    private bool _dragRemove;
    private bool _deferredRebuild;
    private DropShadowEffect? _dragShadow;
    private bool _autoHidden;
    private long _autoHideLastKeep;
    private int _openMenuCount;
    private double _dockedLeft;
    private double _dockedTop;
    private readonly DispatcherTimer _previewShowTimer;
    private readonly DispatcherTimer _previewHideTimer;
    private DockPreviewWindow? _previewWindow;
    private DockItem? _previewItem;
    private bool _previewPointerInside;

    public DockWindow(
        SettingsStore settingsStore,
        AppCatalogService catalog,
        WindowTrackerService tracker,
        IconService icons,
        ThemeService theme,
        Action openLaunchpad,
        Func<bool> getStartWithWindows,
        Action<bool> setStartWithWindows)
    {
        _settingsStore = settingsStore;
        _catalog = catalog;
        _tracker = tracker;
        _icons = icons;
        _theme = theme;
        _openLaunchpad = openLaunchpad;
        _getStartWithWindows = getStartWithWindows;
        _setStartWithWindows = setStartWithWindows;

        InitializeComponent();

        _shadowEffect = new DropShadowEffect
        {
            BlurRadius = 24,
            ShadowDepth = 4,
            Direction = 270,
            Opacity = 0.48,
            Color = Colors.Black,
            RenderingBias = RenderingBias.Quality,
        };
        ShadowShape.Effect = _shadowEffect;
        _blurBrush = new ImageBrush
        {
            Stretch = Stretch.Fill,
            ViewboxUnits = BrushMappingMode.RelativeToBoundingBox,
        };
        _backdrop = new DockBackdrop();
        _backdrop.Updated += OnBackdropChanged;
        _backdrop.Failed += OnBackdropChanged;

        _tooltipTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(280),
        };
        _tooltipTimer.Tick += (_, _) =>
        {
            _tooltipTimer.Stop();
            ShowTooltip();
        };

        // Hover previews: after the name bubble has appeared on a running app icon, show the live
        // window cards above the Dock. Leaving the icon starts a short grace period so the pointer
        // can travel up into the preview without it vanishing.
        _previewShowTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(480),
        };
        _previewShowTimer.Tick += (_, _) =>
        {
            _previewShowTimer.Stop();
            if (_disposed || _dragItem is not null || Visibility != Visibility.Visible)
            {
                return;
            }

            var item = FindItemForElement(_hoveredElement);
            if (item?.Group is { Windows.Count: > 0 } group)
            {
                ShowPreview(item, group);
            }
        };
        _previewHideTimer = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(240),
        };
        _previewHideTimer.Tick += (_, _) =>
        {
            _previewHideTimer.Stop();
            if (_previewPointerInside)
            {
                return;
            }

            if (_previewItem is not null && ReferenceEquals(FindItemForElement(_hoveredElement), _previewItem))
            {
                return;
            }

            HidePreview();
        };

        // Keep the Trash icon in sync with the Recycle Bin's empty/full state while running.
        _trashTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(2),
        };
        _trashTimer.Tick += (_, _) =>
        {
            if (_disposed || Visibility != Visibility.Visible)
            {
                return;
            }

            if (RecycleBinService.HasItems() != _trashFull)
            {
                RebuildItems(force: false);
            }
        };
        _trashTimer.Start();

        _autoHideTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(110),
        };
        _autoHideTimer.Tick += (_, _) => OnAutoHideTick();

        // Explorer forgets every AppBar when it restarts and another AppBar/taskbar move can
        // change the negotiated band without a reliable callback; reconcile slowly like the top bar.
        _bandWatchdog = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(1500),
        };
        _bandWatchdog.Tick += (_, _) => CheckDockBand();
        _bandWatchdog.Start();

        SourceInitialized += OnSourceInitialized;
        Closing += (_, _) => ReleaseAppBar(forgetRegistration: true);
        Closed += (_, _) => Dispose();
        _tracker.Changed += OnTrackerChanged;
        _theme.Changed += OnThemeChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        ContextMenuOpening += OnContextMenuOpening;
        ContextMenu = BuildBackgroundMenu();

        ApplyTheme();
        RebuildItems(force: true);
        UpdateAutoHideTimer();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _tooltipTimer.Stop();
        _trashTimer.Stop();
        _autoHideTimer.Stop();
        _bandWatchdog.Stop();
        ReleaseAppBar(forgetRegistration: true);
        _previewShowTimer.Stop();
        _previewHideTimer.Stop();
        _previewWindow?.Close();
        _previewWindow = null;
        StopAnimation();
        _tracker.Changed -= OnTrackerChanged;
        _theme.Changed -= OnThemeChanged;
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        _backdrop.Updated -= OnBackdropChanged;
        _backdrop.Failed -= OnBackdropChanged;
        _backdrop.Dispose();
        _source?.RemoveHook(WndProc);
        _source = null;
        GC.SuppressFinalize(this);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this);
        var hwnd = handle.Handle;
        var exStyle = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, (nint)exStyle);

        _source = HwndSource.FromHwnd(hwnd);
        _source?.AddHook(WndProc);
        _taskbarCreatedMessage = NativeMethods.RegisterWindowMessage("TaskbarCreated");
        SyncBackdrop();
        // Reserve the Dock's AppBar band now that the HWND and final DPI are available.
        RefreshPlacement();
    }

    /// <summary>
    /// Removes the Dock's AppBar reservation. Called before the native taskbar is restored on
    /// exit and whenever auto-hide turns the Dock into an overlay, so the shell gives the work
    /// area back immediately.
    /// </summary>
    public void ReleaseAppBar(bool forgetRegistration = false)
    {
        try
        {
            _appBar?.Remove();
        }
        catch (Exception)
        {
            // Teardown/Explorer-restart paths must never throw.
        }

        if (forgetRegistration)
        {
            _appBar = null;
        }

        _appBarHasBand = false;
        _appBarStale = false;
        _appBarEdge = uint.MaxValue;
        _appBarThickness = 0;
    }

    private void OnThemeChanged()
    {
        if (_disposed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(OnThemeChanged);
            return;
        }

        ApplyTheme();
        SyncBackdrop();
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (!string.IsNullOrEmpty(e.PropertyName)
            && !e.PropertyName.Equals(nameof(SystemParameters.WorkArea), StringComparison.Ordinal))
        {
            return;
        }

        Dispatcher.BeginInvoke(RefreshPlacement);
    }

    /// <summary>
    /// Re-negotiates the Dock's AppBar band, re-centres the Dock and re-asserts its topmost
    /// z-order after a resolution, scale, taskbar, AppBar or settings change.
    /// </summary>
    public void RefreshPlacement()
    {
        if (_disposed)
        {
            return;
        }

        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(RefreshPlacement);
            return;
        }

        ApplyLayout(CurrentOrUnitScales());
        EnsureTopmost();
    }

    private void OnTaskbarCreated()
    {
        if (_disposed)
        {
            return;
        }

        // Explorer restarted and forgot every AppBar: register again and re-reserve the band.
        _appBar?.Reset();
        _appBarHasBand = false;
        _appBarStale = true;
        RefreshPlacement();
    }

    private void OnAppBarPosChanged()
    {
        if (_disposed)
        {
            return;
        }

        // Another AppBar or the taskbar moved: let the shell re-negotiate our strip.
        _appBarStale = true;
        RefreshPlacement();
    }

    /// <summary>Puts the Dock back at the top of the topmost band after another topmost window nudged it down.</summary>
    private void EnsureTopmost()
    {
        if (_disposed || Visibility != Visibility.Visible)
        {
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero)
        {
            return;
        }

        NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
    }

    private uint AppBarEdgeFor(DockPlacement placement) => placement switch
    {
        DockPlacement.Left => AppBarNative.ABE_LEFT,
        DockPlacement.Right => AppBarNative.ABE_RIGHT,
        _ => AppBarNative.ABE_BOTTOM,
    };

    /// <summary>
    /// Registers up to the requested screen edge and keeps the band that the shell actually
    /// granted (which can be pushed inward by the taskbar or another AppBar). Returns null while
    /// auto-hide is on, when the Dock intentionally floats over the full work area.
    /// </summary>
    private RECT? UpdateDockAppBar(DockPlacement placement, double pillThickness)
    {
        if (_disposed)
        {
            return null;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero)
        {
            return null;
        }

        var dock = _settingsStore.Settings.Dock;
        if (dock.AutoHide)
        {
            if (_appBarHasBand || _appBar is { IsRegistered: true })
            {
                ReleaseAppBar();
            }

            return null;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var scale = DockPlacementInfo.IsVertical(placement)
            ? (dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0)
            : (dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0);
        var thickness = DockReservation.ThicknessPixels(pillThickness, dock.BottomMargin, scale);
        var edge = AppBarEdgeFor(placement);
        if (_appBarHasBand && !_appBarStale && _appBarEdge == edge && _appBarThickness == thickness)
        {
            return _appBarBand;
        }

        _appBar ??= new AppBarRegistration(hwnd, WmAppBarCallback);
        var monitor = NativeMethods.GetPrimaryMonitorBounds().ToPixelRect();
        var proposed = DockReservation.Band(placement, monitor, thickness);
        var proposedPixels = new RECT
        {
            Left = (int)Math.Round(proposed.Left),
            Top = (int)Math.Round(proposed.Top),
            Right = (int)Math.Round(proposed.Right),
            Bottom = (int)Math.Round(proposed.Bottom),
        };

        _appBarBand = _appBar.ReserveBand(edge, proposedPixels, thickness);
        _appBarEdge = edge;
        _appBarThickness = thickness;
        _appBarHasBand = true;
        _appBarStale = false;
        return _appBarBand;
    }

    private void CheckDockBand()
    {
        if (_disposed)
        {
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero || _settingsStore.Settings.Dock.AutoHide)
        {
            return;
        }

        if (!_appBarHasBand || _appBar is not { IsRegistered: true } || _appBarStale)
        {
            RefreshPlacement();
            return;
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
        var scaleY = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;
        var workArea = SystemParameters.WorkArea;
        var workPixels = new PixelRect(
            workArea.Left * scaleX,
            workArea.Top * scaleY,
            workArea.Width * scaleX,
            workArea.Height * scaleY);
        var band = _appBarBand.ToPixelRect();
        if (!DockReservation.ReservesWorkArea(DockPlacementInfo.Parse(_settingsStore.Settings.Dock.Position), band, workPixels))
        {
            _appBarStale = true;
            RefreshPlacement();
        }
    }

    private void ApplyTheme()
    {
        var palette = _theme.Palette;
        Pill.BorderBrush = palette.DockBorder;
        PillSheen.BorderBrush = palette.DockRim;
        ApplyPillBackground();
        _shadowEffect.Color = palette.ShadowColor;
        _shadowEffect.Opacity = palette.Theme == AppTheme.Light ? 0.28 : 0.52;

        TooltipBubble.Background = palette.PopupOpaque;
        TooltipBubble.BorderBrush = palette.PopupBorder;
        TooltipText.Foreground = palette.TextPrimary;
        TooltipArrow.Fill = palette.PopupOpaque;

        foreach (UIElement child in Strip.Children)
        {
            if (child is DockItemElement item)
            {
                item.ApplyTheme(palette);
            }
            else if (child is DockSeparatorElement separator)
            {
                separator.ApplyTheme(palette);
            }
        }
    }

    /// <summary>
    /// Paints the pill with the live blurred backdrop (tinted glass overlay on top) when Windows
    /// transparency effects are on and the capture is working, and with the opaque themed pill
    /// otherwise. The background brush is clipped to the Border's anti-aliased rounded corners.
    /// </summary>
    private void ApplyPillBackground()
    {
        if (_disposed)
        {
            return;
        }

        var palette = _theme.Palette;
        Brush background;
        Brush sheen;
        if (!palette.UseAcrylic)
        {
            background = palette.DockOpaque;
            sheen = palette.DockSheen;
        }
        else if (_backdrop.Bitmap is { } bitmap)
        {
            if (!ReferenceEquals(_blurBrush.ImageSource, bitmap))
            {
                _blurBrush.ImageSource = bitmap;
            }

            // The backdrop is captured for the largest pill this Dock can reach, so hovering and
            // re-arranging never tears down the capture; show the slice behind the current
            // (possibly magnified) pill size. Bottom docks crop horizontally, side docks vertically.
            var captureWidth = _backdropCaptureWidthDip;
            var captureHeight = _backdropCaptureHeightDip;
            Rect viewbox;
            if (captureWidth > 0 && captureHeight > 0 && _pillW > 0 && _pillH > 0
                && (_pillW < captureWidth || _pillH < captureHeight))
            {
                var x = Math.Clamp((captureWidth - _pillW) / (2 * captureWidth), 0, 1);
                var y = Math.Clamp((captureHeight - _pillH) / (2 * captureHeight), 0, 1);
                var w = Math.Min(1, _pillW / captureWidth);
                var h = Math.Min(1, _pillH / captureHeight);
                viewbox = new Rect(x, y, w, h);
            }
            else
            {
                viewbox = new Rect(0, 0, 1, 1);
            }
            if (_blurBrush.Viewbox != viewbox)
            {
                _blurBrush.Viewbox = viewbox;
            }

            background = _blurBrush;
            sheen = palette.DockGlass;
        }
        else
        {
            // Transparency is on but the backdrop sample is unavailable: keep the Dock readable
            // with the solid themed glass colour and its top-lit sheen.
            background = palette.DockOpaque;
            sheen = palette.DockSheen;
        }

        if (!ReferenceEquals(Pill.Background, background))
        {
            Pill.Background = background;
        }

        if (!ReferenceEquals(PillSheen.Background, sheen))
        {
            PillSheen.Background = sheen;
        }
    }

    private void OnBackdropChanged() => ApplyPillBackground();

    /// <summary>
    /// Keeps the live backdrop capture sampling behind the pill while the Dock is visible with
    /// transparency effects on, and pauses it otherwise. Geometry is only re-applied when the
    /// physical pill rectangle, scale or screen bounds change, so calling this from the hover
    /// animation loop is cheap.
    /// </summary>
    private void SyncBackdrop()
    {
        if (_disposed || _backdrop is null)
        {
            return;
        }

        if (!_theme.Palette.UseAcrylic
            || Visibility != Visibility.Visible
            || _autoHidden
            || _source is null
            || _pillW <= 0
            || _pillH <= 0)
        {
            _backdrop.Suspend();
            ApplyPillBackground();
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero || !NativeMethods.GetWindowRect(hwnd, out var rect))
        {
            _backdrop.Suspend();
            ApplyPillBackground();
            return;
        }

        var dpi = NativeMethods.GetDpiForWindow(hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        // Capture the envelope the pill can take, centred on the pill. Hover magnification changes
        // the pill size every animation frame, so keying the capture to the envelope keeps the
        // magnifier window alive while ApplyPillBackground crops the live slice.
        var placement = DockPlacementInfo.Parse(_settingsStore.Settings.Dock.Position);
        var vertical = DockPlacementInfo.IsVertical(placement);
        var captureWidthDip = vertical ? _pillW : (_maxPillW > _pillW ? _maxPillW : _pillW);
        var captureHeightDip = vertical ? (_maxPillH > _pillH ? _maxPillH : _pillH) : _pillH;
        var centerPixels = rect.Left + (int)Math.Round((_pillX + _pillW / 2.0) * scale);
        var centerPixelsY = rect.Top + (int)Math.Round((_pillY + _pillH / 2.0) * scale);
        var pillWidth = Math.Max(1, (int)Math.Round(captureWidthDip * scale));
        var pillHeight = Math.Max(1, (int)Math.Round(captureHeightDip * scale));
        var pillLeft = centerPixels - pillWidth / 2;
        var pillTop = centerPixelsY - pillHeight / 2;
        _backdropCaptureWidthDip = captureWidthDip;
        _backdropCaptureHeightDip = captureHeightDip;
        _backdrop.Configure(pillLeft, pillTop, pillWidth, pillHeight, scale, hwnd);
        ApplyPillBackground();
    }

    /// <summary>
    /// The drop shadow and the spare room reserved for magnification give the layered window
    /// pixels with non-zero alpha outside the actual pill. Let the mouse pass through those
    /// pixels so the dock never swallows clicks meant for the window underneath.
    /// </summary>
    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if ((uint)msg == WmAppBarCallback)
        {
            var code = (uint)wParam;
            if (code == AppBarNative.ABN_POSCHANGED)
            {
                Dispatcher.BeginInvoke(OnAppBarPosChanged);
            }
            else if (code == AppBarNative.ABN_FULLSCREENAPP)
            {
                Dispatcher.BeginInvoke(RefreshVisibility);
            }

            return nint.Zero;
        }

        if (_taskbarCreatedMessage != 0 && (uint)msg == _taskbarCreatedMessage)
        {
            Dispatcher.BeginInvoke(OnTaskbarCreated);
        }

        if (msg != NativeMethods.WM_NCHITTEST || _disposed)
        {
            return nint.Zero;
        }

        var bits = lParam.ToInt64();
        var screenPoint = new Point((short)(bits & 0xFFFF), (short)((bits >> 16) & 0xFFFF));
        var local = PointFromScreen(screenPoint);
        if (!IsInteractivePoint(local))
        {
            handled = true;
            return new nint(NativeMethods.HTTRANSPARENT);
        }

        return nint.Zero;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (_disposed)
        {
            return;
        }

        _appBarStale = true;
        Dispatcher.BeginInvoke(RefreshPlacement);
    }

    private bool IsInteractivePoint(Point point)
    {
        if (Pill.ActualWidth > 0 && Pill.ActualHeight > 0)
        {
            var pillOrigin = Pill.TranslatePoint(new Point(0, 0), this);
            var pillRect = new Rect(pillOrigin.X, pillOrigin.Y, Pill.ActualWidth, Pill.ActualHeight);
            if (pillRect.Contains(point))
            {
                return true;
            }
        }

        foreach (UIElement child in Strip.Children)
        {
            if (child is not FrameworkElement { ActualWidth: > 0, ActualHeight: > 0 } element)
            {
                continue;
            }

            var origin = element.TranslatePoint(new Point(0, 0), this);
            if (new Rect(origin.X, origin.Y, element.ActualWidth, element.ActualHeight).Contains(point))
            {
                return true;
            }
        }

        return false;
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
        if (_tracker.IsFullscreen || _suppressed)
        {
            return;
        }

        RebuildItems(force: false);
        RefreshPreview();
    }

    /// <summary>Hide while Launchpad is open, without losing track of running apps.</summary>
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
        if (hide)
        {
            // Do not leave the row half-magnified or a tooltip armed while the Dock is hidden
            // (fullscreen app, Launchpad opened from the tray or orb menu).
            ResetHoverState();
        }

        var target = hide ? Visibility.Hidden : Visibility.Visible;
        if (Visibility != target)
        {
            Visibility = target;
        }

        UpdateWindowPosition();
        SyncBackdrop();
    }

    /// <summary>
    /// Screen rectangle (physical pixels) the Dock and its breathing margin occupy, which desktop
    /// icons must stay out of. The whole window is used so the room reserved for hovering
    /// magnification is included too.
    /// </summary>
    public GridRect? GetReservedRectPixels()
    {
        if (_disposed)
        {
            return null;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero
            || !NativeMethods.GetWindowRect(hwnd, out var rect)
            || rect.Right <= rect.Left
            || rect.Bottom <= rect.Top)
        {
            return null;
        }

        var dpi = NativeMethods.GetDpiForWindow(hwnd);
        var scale = dpi > 0 ? dpi / 96.0 : 1.0;
        var margin = (int)Math.Ceiling(12 * scale);
        if (_autoHidden)
        {
            return null;
        }

        if (_pillW > 0 && _pillH > 0)
        {
            // Reserve only the visible pill and a small breathing margin, not the whole layered
            // window (which also contains transparent hover, tooltip and preview room).
            var left = (int)Math.Floor((_dockedLeft + _pillX) * scale) - margin;
            var top = (int)Math.Floor((_dockedTop + _pillY) * scale) - margin;
            var right = (int)Math.Ceiling((_dockedLeft + _pillX + _pillW) * scale) + margin;
            var bottom = (int)Math.Ceiling((_dockedTop + _pillY + _pillH) * scale) + margin;
            return new GridRect(left, top, right, bottom);
        }

        return new GridRect(rect.Left - margin, rect.Top - margin, rect.Right + margin, rect.Bottom + margin);
    }

    /// <summary>Show the dock on demand (for example from the tray menu) even if it was hidden.</summary>
    public void Reveal()
    {
        _suppressed = false;
        StopAnimation();
        if (Visibility != Visibility.Visible)
        {
            Visibility = Visibility.Visible;
        }

        _autoHideLastKeep = Environment.TickCount64;
        SetAutoHidden(false);
        UpdateWindowPosition();
        SyncBackdrop();
    }

    private void RebuildItems(bool force)
    {
        if (_dragItem is not null)
        {
            // Tracker, theme or tray events must not replace the icon row mid-drag.
            _deferredRebuild = true;
            return;
        }

        var groups = _tracker.Groups;
        var matched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var next = new List<DockItem>();

        // Finder and Launchpad are fixed at the left end of the Dock, like macOS. Finder replaces
        // the old "File Explorer" pin so the same app never appears twice.
        var finderPin = CreateFinderPin();
        var finderGroup = PinMatcher.FindGroup(finderPin, groups, matched);
        if (finderGroup is not null)
        {
            matched.Add(finderGroup.Key);
        }

        next.Add(new DockItem
        {
            Key = FinderKey,
            Name = "Finder",
            IsFinder = true,
            Group = finderGroup,
            Icon = _icons.GetFinderIcon(),
        });
        next.Add(new DockItem
        {
            Key = LauncherKey,
            Name = "Launcher",
            IsLauncher = true,
            Icon = _icons.GetLauncherIcon(),
        });

        foreach (var pin in _settingsStore.Settings.PinnedApps)
        {
            if (pin.Id.Equals(ExplorerPinId, StringComparison.OrdinalIgnoreCase)
                || pin.MatchKey.Equals(finderPin.MatchKey, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var kind = DockDrop.Classify(pin);
            var group = kind == DockPinKind.App ? PinMatcher.FindGroup(pin, groups, matched) : null;
            if (group is not null)
            {
                matched.Add(group.Key);
            }

            var icon = ResolvePinIcon(pin, kind);
            next.Add(new DockItem
            {
                Key = pin.MatchKey,
                Name = pin.Name,
                Pin = pin,
                PinKind = kind,
                Group = group,
                Icon = icon,
            });
        }

        var unpinned = groups
            .Where(g => !matched.Contains(g.Key))
            .Select(g => (Group: g, Entry: FindCatalogEntry(g)))
            .OrderBy(x => x.Entry?.Name ?? x.Group.DisplayName, StringComparer.OrdinalIgnoreCase);

        foreach (var (group, entry) in unpinned)
        {
            var name = entry?.Name ?? group.DisplayName;
            var exe = group.Windows.Count > 0 ? group.Windows[0].ExecutablePath : "";
            var icon = entry is not null
                ? ResolveIcon(entry.IconPath, entry.IconIndex, entry.TargetPath, name)
                : ResolveIcon(exe, 0, exe, name);

            next.Add(new DockItem
            {
                Key = group.Key,
                Name = name,
                Pin = null,
                Group = group,
                Icon = icon,
            });
        }

        // Minimised windows get their own tiles next to the Trash when the option is on, so a
        // minimised window can be brought back with a single click instead of hunting its app.
        if (_settingsStore.Settings.Dock.ShowMinimizedWindows)
        {
            var minimized = groups
                .SelectMany(g => g.Windows.Where(w => w.IsMinimized).Select(w => (Group: g, Window: w)))
                .OrderBy(x => x.Window.Title, StringComparer.OrdinalIgnoreCase);

            foreach (var (group, window) in minimized)
            {
                var exe = window.ExecutablePath;
                var title = string.IsNullOrWhiteSpace(window.Title) ? group.DisplayName : window.Title.Trim();
                var icon = exe.Length > 0
                    ? ResolveIcon(exe, 0, exe, group.DisplayName)
                    : ResolveIcon(null, 0, null, group.DisplayName);
                next.Add(new DockItem
                {
                    Key = "window:" + window.Handle.ToString("x"),
                    Name = title,
                    IsWindowItem = true,
                    Window = window,
                    WindowGroupKey = group.Key,
                    Icon = icon,
                });
            }
        }

        // The Trash sits at the right end behind a hairline divider, like the macOS Dock.
        next.Add(new DockItem
        {
            Key = TrashKey,
            Name = "Recycle Bin",
            IsTrash = true,
            Icon = TrashIcon(),
        });

        var sameShape = !force
            && next.Count == _items.Count
            && next.Select(i => i.Key).SequenceEqual(_items.Select(i => i.Key), StringComparer.OrdinalIgnoreCase);

        if (sameShape)
        {
            for (var i = 0; i < next.Count; i++)
            {
                var existing = _items[i];
                var updated = next[i];
                existing.Name = updated.Name;
                existing.Pin = updated.Pin;
                existing.PinKind = updated.PinKind;
                existing.Group = updated.Group;
                existing.Icon = updated.Icon;
                existing.IsTrash = updated.IsTrash;
                existing.IsFinder = updated.IsFinder;
                existing.IsLauncher = updated.IsLauncher;
                existing.IsWindowItem = updated.IsWindowItem;
                existing.Window = updated.Window;
                existing.WindowGroupKey = updated.WindowGroupKey;

                if (existing.Element is not null)
                {
                    existing.Element.Label = FormatDockLabel(existing.Name, existing.Group);
                    existing.Element.IndicatorSide = IndicatorSideForCurrentPlacement();
                    existing.Element.ShowDots = _settingsStore.Settings.Dock.ShowDots;
                    existing.Element.UpdateState(
                        existing.Icon,
                        existing.Group is not null,
                        existing.Group?.ActiveWindow is not null,
                        existing.Group?.Windows.Count ?? 1,
                        BadgeFor(existing),
                        existing.IsWindowItem);
                    existing.Element.ContextMenu = BuildItemMenu(existing);
                }
            }

            ApplyLayout(CurrentOrUnitScales());
            return;
        }

        ClearHover();
        HidePreview();
        StopAnimation();
        _items.Clear();
        _items.AddRange(next);
        Strip.Children.Clear();

        foreach (var item in _items)
        {
            if (item.IsTrash)
            {
                var separator = new DockSeparatorElement();
                separator.ApplyTheme(_theme.Palette);
                Strip.Children.Add(separator);
            }

            var element = new DockItemElement
            {
                Label = FormatDockLabel(item.Name, item.Group),
                Icon = item.Icon,
                IsRunning = item.Group is not null,
                IsActive = item.Group?.ActiveWindow is not null,
                WindowCount = Math.Max(1, item.Group?.Windows.Count ?? 1),
                Badge = BadgeFor(item),
                IsWindowItem = item.IsWindowItem,
                ShowDots = _settingsStore.Settings.Dock.ShowDots,
                IndicatorSide = IndicatorSideForCurrentPlacement(),
                ContextMenu = BuildItemMenu(item),
            };
            element.ApplyTheme(_theme.Palette);

            var captured = item;
            element.Clicked += (_, _) => OnItemClicked(captured);
            element.DragStarted += (dragged, point) => OnItemDragStarted(captured, dragged, point);
            element.DragMoved += (dragged, point) => OnItemDragMoved(captured, dragged, point);
            element.DragCompleted += (dragged, point, cancelled) => OnItemDragCompleted(captured, dragged, point, cancelled);

            item.Element = element;
            Strip.Children.Add(element);
        }

        var count = Strip.Children.Count;
        _currentScales = new double[count];
        Array.Fill(_currentScales, DockLayout.MinScale);
        _targetScales = new double[count];
        Array.Fill(_targetScales, DockLayout.MinScale);

        ApplyLayout(_currentScales);
    }

    private static string FormatDockLabel(string name, AppWindowGroup? group)
    {
        var count = group?.Windows.Count ?? 0;
        return count > 1 ? $"{name} · {count} windows" : name;
    }

    private static string EscapeMenuHeader(string text) => text.Replace("_", "__");

    private static string WindowMenuTitle(WindowInfo window, int index)
    {
        var title = string.IsNullOrWhiteSpace(window.Title) ? $"Window {index + 1}" : window.Title.Trim();
        if (title.Length > 48)
        {
            title = title[..47] + "…";
        }

        if (window.IsMinimized)
        {
            title += " (minimized)";
        }

        return title;
    }

    /// <summary>
    /// When an app has several windows, list each one at the top of its Dock menu so a specific
    /// window can be brought forward directly instead of cycling through them.
    /// </summary>
    private void AddWindowList(ContextMenu menu, AppWindowGroup group, string groupKey)
    {
        if (group.Windows.Count <= 1)
        {
            return;
        }

        menu.Items.Add(new MenuItem
        {
            Header = $"Open windows ({group.Windows.Count})",
            IsEnabled = false,
        });

        for (var i = 0; i < group.Windows.Count; i++)
        {
            var window = group.Windows[i];
            var handle = window.Handle;
            var entry = new MenuItem
            {
                Header = EscapeMenuHeader(WindowMenuTitle(window, i)),
                IsCheckable = true,
                IsChecked = window.IsActive,
            };
            entry.Click += (_, _) =>
            {
                var current = FindGroup(groupKey);
                if (current is not null && current.Windows.Any(w => w.Handle == handle))
                {
                    _tracker.ActivateWindow(handle);
                }
            };
            menu.Items.Add(entry);
        }

        menu.Items.Add(new Separator());
    }

    private ImageSource TrashIcon()
    {
        _trashFull = RecycleBinService.HasItems();
        return _icons.GetRecycleBinIcon(_trashFull, "Recycle Bin");
    }

    private ImageSource ResolveIcon(string? iconPath, int iconIndex, string? targetPath, string fallbackName, string? look = null)
        => _icons.Resolve(iconPath, iconIndex, targetPath, fallbackName, look);

    private ImageSource ResolvePinIcon(PinnedApp pin, DockPinKind kind)
    {
        if (kind == DockPinKind.App)
        {
            return ResolveIcon(pin.IconPath, pin.IconIndex, pin.TargetPath, pin.Name, pin.IconLook);
        }

        // Folder and file pins always use the real shell artwork for that path (wrapped in the
        // shared tile treatment unless the pin asks for "original").
        var icon = _icons.Get(pin.IconPath, pin.IconIndex, pin.IconLook, pin.Name)
            ?? _icons.Get(pin.TargetPath, 0, pin.IconLook, pin.Name)
            ?? _icons.Resolve(pin.IconPath, pin.IconIndex, pin.TargetPath, pin.Name, pin.IconLook);
        return icon;
    }

    private string? BadgeFor(DockItem item)
    {
        if (!_settingsStore.Settings.Dock.ShowBadges || item.Group is null)
        {
            return null;
        }

        var count = WindowBadges.ForWindows(item.Group.Windows.Select(w => (string?)w.Title));
        return WindowBadges.Format(count);
    }

    private DockIndicatorSide IndicatorSideForCurrentPlacement()
        => DockPlacementInfo.Parse(_settingsStore.Settings.Dock.Position) switch
        {
            DockPlacement.Left => DockIndicatorSide.Left,
            DockPlacement.Right => DockIndicatorSide.Right,
            _ => DockIndicatorSide.Bottom,
        };

    private void OnItemClicked(DockItem item)
    {
        ClearHover();
        HidePreview();
        if (item.IsTrash)
        {
            RecycleBinService.Open();
            return;
        }

        if (item.IsLauncher)
        {
            _openLaunchpad();
            return;
        }

        if (item.IsFinder)
        {
            if (item.Group is { } finderGroup)
            {
                _tracker.ActivateOrToggle(finderGroup);
            }
            else
            {
                StartBounce(item);
                LaunchNewFinderWindow();
                _tracker.Refresh();
            }

            return;
        }

        if (item.IsWindowItem && item.Window is { } window)
        {
            _tracker.ActivateWindow(window.Handle);
            return;
        }

        if (item.Pin is { } pin)
        {
            var kind = item.PinKind;
            if (kind == DockPinKind.Folder)
            {
                if (_settingsStore.Settings.Dock.EnableStacks)
                {
                    ShowFolderStack(item, pin);
                }
                else
                {
                    StartBounce(item);
                    ShellLauncher.Launch(pin);
                    _tracker.Refresh();
                }

                return;
            }

            if (kind == DockPinKind.File)
            {
                StartBounce(item);
                ShellLauncher.Launch(pin);
                _tracker.Refresh();
                return;
            }

            var group = PinMatcher.FindGroup(pin, _tracker.Groups);
            if (group is not null)
            {
                _tracker.ActivateOrToggle(group);
            }
            else
            {
                StartBounce(item);
                ShellLauncher.Launch(pin);
                _tracker.Refresh();
            }
        }
        else if (item.Group is { } group)
        {
            _tracker.ActivateOrToggle(group);
        }
    }

    private void ShowFolderStack(DockItem item, PinnedApp pin)
    {
        var menu = new ContextMenu();
        TrackMenu(menu);
        var directory = Environment.ExpandEnvironmentVariables(pin.TargetPath.Trim().Trim('"'));
        string[] entries = [];
        try
        {
            if (Directory.Exists(directory))
            {
                entries = Directory.GetFileSystemEntries(directory);
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not list folder stack '{directory}'", ex);
        }

        var ordered = entries
            .OrderByDescending(Directory.Exists)
            .ThenBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
            .Take(40)
            .ToArray();

        if (ordered.Length == 0)
        {
            menu.Items.Add(new MenuItem { Header = "(Empty)", IsEnabled = false });
        }
        else
        {
            foreach (var path in ordered)
            {
                var entry = path;
                var name = Path.GetFileName(entry);
                if (string.IsNullOrWhiteSpace(name))
                {
                    name = entry;
                }

                AddMenuItem(menu, EscapeMenuHeader(name), () =>
                {
                    ShellLauncher.Launch(entry, null, null);
                    _tracker.Refresh();
                });
            }
        }

        menu.Items.Add(new Separator());
        AddMenuItem(menu, "Open in File Explorer", () =>
        {
            ShellLauncher.Launch(pin.TargetPath, null, null);
            _tracker.Refresh();
        });

        if (item.Element is { } element)
        {
            menu.PlacementTarget = element;
            menu.Placement = DockPlacementInfo.Parse(_settingsStore.Settings.Dock.Position) switch
            {
                DockPlacement.Left => PlacementMode.Right,
                DockPlacement.Right => PlacementMode.Left,
                _ => PlacementMode.Top,
            };
        }

        menu.IsOpen = true;
    }

    private void OnRootMouseMove(object sender, MouseEventArgs e)
    {
        if (_items.Count == 0 || _dragItem is not null)
        {
            return;
        }

        var offset = MainAxisPointerOffset(e.GetPosition(this));
        UpdateTargetScales(offset);
        UpdateHover(e.GetPosition(Strip));
    }

    private double MainAxisPointerOffset(Point pointInWindow)
        => DockPlacementInfo.IsVertical(DockPlacementInfo.Parse(_settingsStore.Settings.Dock.Position))
            ? pointInWindow.Y - ActualHeight / 2.0
            : pointInWindow.X - ActualWidth / 2.0;

    private bool IsAppSlot(DockItem item)
        => !item.IsFinder
            && !item.IsLauncher
            && !item.IsTrash
            && !item.IsWindowItem
            && (item.Pin is not null || item.Group is not null);

    private int CountAppSlots()
    {
        var count = 0;
        foreach (var item in _items)
        {
            if (IsAppSlot(item))
            {
                count++;
            }
        }

        return count;
    }

    private void OnRootMouseLeave(object sender, MouseEventArgs e)
    {
        if (_items.Count == 0 || _dragItem is not null)
        {
            return;
        }

        ClearHover();
        UpdateTargetScales(double.NaN);
        if (_previewItem is not null)
        {
            // The pointer may be on its way up to the preview cards; give it a moment to arrive.
            _previewHideTimer.Start();
        }
    }

    private void OnItemDragStarted(DockItem item, DockItemElement element, Point screenPoint)
    {
        if (_disposed || _dragItem is not null || !CanDragItem(item) || !ReferenceEquals(item.Element, element))
        {
            return;
        }

        var childIndex = Strip.IndexOf(element);
        var appCount = CountAppSlots();
        if (!IsAppSlot(item) || childIndex < 2 || childIndex > 1 + appCount || appCount <= 0)
        {
            return;
        }

        ClearHover();
        ResetHoverState();

        _dragItem = item;
        _dragElement = element;
        _dragRemove = false;
        _dragOriginalOrder = _items.GetRange(2, appCount);
        var pointerInStrip = Strip.PointFromScreen(screenPoint);
        var pointerMain = Strip.IsVertical ? pointerInStrip.Y : pointerInStrip.X;
        _dragGrabOffsetMain = pointerMain - Strip.SlotCenter(childIndex);

        _dragShadow ??= new DropShadowEffect
        {
            BlurRadius = 16,
            ShadowDepth = 4,
            Direction = 270,
            Opacity = 0.46,
            Color = Colors.Black,
            RenderingBias = RenderingBias.Quality,
        };
        element.Effect = _dragShadow;
        element.RenderTransformOrigin = new Point(0.5, 0.5);
        Panel.SetZIndex(element, 50);
        UpdateDragVisual(screenPoint, allowReorder: false);
    }

    private void OnItemDragMoved(DockItem item, DockItemElement element, Point screenPoint)
    {
        if (!ReferenceEquals(item, _dragItem) || !ReferenceEquals(element, _dragElement))
        {
            return;
        }

        if (Keyboard.IsKeyDown(Key.Escape))
        {
            element.CancelDrag();
            CancelActiveDrag(restoreOrder: true);
            return;
        }

        UpdateDragVisual(screenPoint, allowReorder: true);
    }

    private void OnItemDragCompleted(DockItem item, DockItemElement element, Point screenPoint, bool cancelled)
    {
        if (!ReferenceEquals(item, _dragItem) || !ReferenceEquals(element, _dragElement))
        {
            return;
        }

        if (cancelled)
        {
            CancelActiveDrag(restoreOrder: true);
            return;
        }

        // The pointer-up point decides the final position (the last mouse-move may have been a
        // pixel away); then clean up the lifted icon before committing the order.
        UpdateDragVisual(screenPoint, allowReorder: true);
        var droppedOutside = _dragRemove;
        var moved = DragOrderChanged();
        FinishDragVisuals();
        _dragItem = null;
        _dragElement = null;
        _dragRemove = false;

        if (droppedOutside && item.Pin is { } draggedPin)
        {
            // Dragging a pinned icon far out of the Dock unpins it, like macOS.
            _dragOriginalOrder = null;
            Unpin(draggedPin);
        }
        else if (moved)
        {
            CommitDragOrder(item);
        }
        else
        {
            _dragOriginalOrder = null;
            RebuildItems(force: false);
        }

        RestoreHoverAfterDrag(screenPoint);
        if (_deferredRebuild)
        {
            _deferredRebuild = false;
            RebuildItems(force: false);
        }
    }

    private bool CanDragItem(DockItem item) => IsAppSlot(item);

    private void UpdateDragVisual(Point screenPoint, bool allowReorder)
    {
        if (_dragItem is not { Element: { } element })
        {
            return;
        }

        var childIndex = Strip.IndexOf(element);
        if (childIndex < 0)
        {
            return;
        }

        var pointerInStrip = Strip.PointFromScreen(screenPoint);
        var local = PointFromScreen(screenPoint);
        var outside = local.X < _pillX - DragRemoveDistance
            || local.X > _pillX + _pillW + DragRemoveDistance
            || local.Y < _pillY - DragRemoveDistance
            || local.Y > _pillY + _pillH + DragRemoveDistance;
        var remove = _dragItem.Pin is not null && outside;
        if (remove != _dragRemove)
        {
            _dragRemove = remove;
            element.IsRemoving = remove;
            element.InvalidateVisual();
        }

        if (allowReorder && !_dragRemove)
        {
            // All app slots are the same size and all scales are frozen at 1 while dragging, so
            // evenly spaced slot centres along the Dock's main axis map the pointer to a slot.
            var appCount = CountAppSlots();
            if (appCount > 0)
            {
                var firstCenter = Strip.SlotCenter(2);
                var step = Strip.IconSize + EffectiveSpacing(Strip.BaseWidths());
                var pointerMain = Strip.IsVertical ? pointerInStrip.Y : pointerInStrip.X;
                var targetApp = step > 0
                    ? (int)Math.Round((pointerMain - firstCenter) / step)
                    : 0;
                targetApp = Math.Clamp(targetApp, 0, appCount - 1);
                var desiredChildIndex = 2 + targetApp;
                if (childIndex != desiredChildIndex)
                {
                    MoveAppItem(childIndex, desiredChildIndex);
                    childIndex = Strip.IndexOf(element);
                    if (childIndex < 0)
                    {
                        return;
                    }
                }
            }
        }

        var slotCenter = Strip.SlotCenter(childIndex);
        var pointerMainAxis = Strip.IsVertical ? pointerInStrip.Y : pointerInStrip.X;
        var offset = pointerMainAxis - _dragGrabOffsetMain - slotCenter;
        const double lift = 3.0;
        if (_dragRemove)
        {
            offset = 0;
        }

        var transform = element.RenderTransform as TransformGroup;
        if (transform is null || transform.Children.Count != 2)
        {
            transform = new TransformGroup();
            transform.Children.Add(new ScaleTransform(1.16, 1.16));
            transform.Children.Add(new TranslateTransform());
            element.RenderTransform = transform;
        }

        if (transform.Children[1] is TranslateTransform translate)
        {
            if (Strip.IsVertical)
            {
                translate.X = Strip.Placement == DockPlacement.Right ? -lift : lift;
                translate.Y = offset;
            }
            else
            {
                translate.X = offset;
                translate.Y = -lift;
            }
        }
    }

    private void MoveAppItem(int oldChildIndex, int newChildIndex)
    {
        var appCount = CountAppSlots();
        if (oldChildIndex < 2
            || newChildIndex < 2
            || oldChildIndex >= 2 + appCount
            || newChildIndex >= 2 + appCount
            || oldChildIndex >= _items.Count
            || newChildIndex >= _items.Count
            || oldChildIndex == newChildIndex)
        {
            return;
        }

        var item = _items[oldChildIndex];
        if (item.Element is null || !IsAppSlot(item))
        {
            return;
        }

        _items.RemoveAt(oldChildIndex);
        _items.Insert(newChildIndex, item);
        Strip.Children.Remove(item.Element);
        Strip.Children.Insert(newChildIndex, item.Element);
        ApplyLayout(CurrentOrUnitScales());
    }

    private bool DragOrderChanged()
    {
        if (_dragOriginalOrder is null)
        {
            return false;
        }

        var count = _dragOriginalOrder.Count;
        for (var i = 0; i < count; i++)
        {
            if (!ReferenceEquals(_items[2 + i], _dragOriginalOrder[i]))
            {
                return true;
            }
        }

        return false;
    }

    private void CancelActiveDrag(bool restoreOrder)
    {
        if (_dragItem is null)
        {
            return;
        }

        if (restoreOrder)
        {
            RestoreOriginalOrder();
        }
        else
        {
            _dragOriginalOrder = null;
        }

        FinishDragVisuals();
        _dragItem = null;
        _dragElement = null;
        ApplyLayout(CurrentOrUnitScales());
        if (_deferredRebuild)
        {
            _deferredRebuild = false;
            RebuildItems(force: false);
        }
    }

    private void RestoreOriginalOrder()
    {
        if (_dragOriginalOrder is not { } original)
        {
            return;
        }

        var appCount = original.Count;
        _items.RemoveRange(2, appCount);
        _items.InsertRange(2, original);
        foreach (var item in original)
        {
            if (item.Element is not null)
            {
                Strip.Children.Remove(item.Element);
            }
        }

        for (var i = 0; i < original.Count; i++)
        {
            if (original[i].Element is { } element)
            {
                Strip.Children.Insert(2 + i, element);
            }
        }

        _dragOriginalOrder = null;
        ApplyLayout(CurrentOrUnitScales());
    }

    private void FinishDragVisuals()
    {
        if (_dragElement is { } element)
        {
            element.RenderTransform = null;
            element.RenderTransformOrigin = new Point(0, 0);
            element.Effect = null;
            element.IsRemoving = false;
            element.InvalidateVisual();
            Panel.SetZIndex(element, 0);
        }

        _dragRemove = false;
    }

    private void CommitDragOrder(DockItem dragged)
    {
        var settings = _settingsStore.Settings;
        if (dragged.Pin is null)
        {
            PinnedApp? pin = null;
            if (dragged.Group is { } group)
            {
                pin = FindCatalogEntry(group)?.ToPinned();
                if (pin is null && group.Windows.Count > 0 && group.Windows[0].ExecutablePath.Length > 0)
                {
                    var exe = group.Windows[0].ExecutablePath;
                    pin = new PinnedApp
                    {
                        Id = "dock:" + group.Key,
                        Name = dragged.Name,
                        TargetPath = exe,
                        IconPath = exe,
                        IconIndex = 0,
                    };
                }
            }

            if (pin is null)
            {
                RestoreOriginalOrder();
                RebuildItems(force: false);
                return;
            }

            // Dragging a running, unpinned app to a new slot keeps it there by pinning it at the
            // dropped position, so the arrangement survives the app quitting or Harbor restarting.
            dragged.Pin = pin;
        }

        var orderedVisible = new List<PinnedApp>();
        foreach (var item in _items)
        {
            if (item.Pin is { } pin)
            {
                orderedVisible.Add(pin);
            }
        }

        var next = DockOrder.ApplyVisibleOrder(settings.PinnedApps, orderedVisible);
        if (next.SequenceEqual(settings.PinnedApps))
        {
            _dragOriginalOrder = null;
            RebuildItems(force: false);
            return;
        }

        settings.PinnedApps.Clear();
        settings.PinnedApps.AddRange(next);
        _dragOriginalOrder = null;
        SaveSettings();
        RebuildItems(force: false);
    }

    private void RestoreHoverAfterDrag(Point screenPoint)
    {
        if (_disposed || Visibility != Visibility.Visible)
        {
            return;
        }

        // Put the Dock back under the pointer's magnification after the drop.
        var local = PointFromScreen(screenPoint);
        UpdateTargetScales(MainAxisPointerOffset(local));
    }

    private void OnContextMenuOpening(object? sender, ContextMenuEventArgs e)
    {
        if (_disposed || _dragItem is not null)
        {
            return;
        }

        // Right-clicking an icon or the pill must not leave the name bubble floating over the
        // menu or the row stuck in its magnified pose.
        ClearHover();
        HidePreview();
        UpdateTargetScales(double.NaN);
    }

    private void ResetHoverState()
    {
        ClearHover();
        HidePreview();
        ResetBounce();
        for (var i = 0; i < _currentScales.Length; i++)
        {
            _currentScales[i] = DockLayout.MinScale;
        }

        for (var i = 0; i < _targetScales.Length; i++)
        {
            _targetScales[i] = DockLayout.MinScale;
        }

        StopAnimation();
        if (Strip.Children.Count > 0)
        {
            Strip.Scales = _currentScales;
            ApplyLayout(_currentScales);
        }
    }

    private void UpdateHover(Point positionInStrip)
    {
        DockItemElement? hovered = null;
        var hoveredIndex = -1;
        for (var i = 0; i < Strip.Children.Count; i++)
        {
            if (Strip.Children[i] is not DockItemElement { ActualWidth: > 0, ActualHeight: > 0 } element)
            {
                continue;
            }

            var origin = element.TranslatePoint(new Point(0, 0), Strip);
            if (positionInStrip.X >= origin.X
                && positionInStrip.X <= origin.X + element.ActualWidth
                && positionInStrip.Y >= origin.Y
                && positionInStrip.Y <= origin.Y + element.ActualHeight)
            {
                hovered = element;
                hoveredIndex = i;
                break;
            }
        }

        if (ReferenceEquals(hovered, _hoveredElement))
        {
            return;
        }

        _hoveredElement = hovered;
        _tooltipIndex = hoveredIndex;
        _tooltipTimer.Stop();
        _previewShowTimer.Stop();
        HidePreview();
        HideTooltip();
        if (hovered is not null)
        {
            _tooltipTimer.Start();
            if (FindItemForElement(hovered)?.Group is { Windows.Count: > 0 })
            {
                _previewShowTimer.Start();
            }
        }
    }

    private DockItem? FindItemForElement(DockItemElement? element)
    {
        if (element is null)
        {
            return null;
        }

        foreach (var item in _items)
        {
            if (ReferenceEquals(item.Element, element))
            {
                return item;
            }
        }

        return null;
    }

    private DockPreviewWindow CreatePreviewWindow()
    {
        var window = new DockPreviewWindow();
        window.WindowActivated += handle =>
        {
            HidePreview();
            _tracker.ActivateWindow(handle);
        };
        window.WindowClosed += handle => _tracker.CloseWindow(handle);
        window.PointerEntered += () =>
        {
            _previewPointerInside = true;
            _previewHideTimer.Stop();
        };
        window.PointerLeft += () =>
        {
            _previewPointerInside = false;
            if (_previewItem is not null)
            {
                _previewHideTimer.Start();
            }
        };
        return window;
    }

    private void ShowPreview(DockItem item, AppWindowGroup group)
    {
        if (_disposed
            || _dragItem is not null
            || Visibility != Visibility.Visible
            || item.Element is not { } element
            || group.Windows.Count == 0)
        {
            return;
        }

        _previewHideTimer.Stop();
        _previewShowTimer.Stop();
        HideTooltip();

        _previewWindow ??= CreatePreviewWindow();
        _previewItem = item;
        _previewPointerInside = false;

        var placement = DockPlacementInfo.Parse(_settingsStore.Settings.Dock.Position);
        if (DockPlacementInfo.IsVertical(placement))
        {
            var center = element.TranslatePoint(new Point(0, element.ActualHeight / 2.0), this);
            var anchorCenterY = Top + center.Y;
            var pillOrigin = Pill.TranslatePoint(new Point(0, 0), this);
            var anchorEdgeX = placement == DockPlacement.Left
                ? Left + pillOrigin.X + Pill.ActualWidth
                : Left + pillOrigin.X;
            _previewWindow.ShowForSide(
                item.Icon,
                group.Windows,
                _theme.Palette,
                placement == DockPlacement.Left,
                anchorCenterY,
                anchorEdgeX,
                SystemParameters.WorkArea);
            return;
        }

        var centerBottom = element.TranslatePoint(new Point(element.ActualWidth / 2.0, 0), this);
        var anchorCenterX = Left + centerBottom.X;
        var pillTopY = Top + Pill.TranslatePoint(new Point(0, 0), this).Y;
        _previewWindow.ShowFor(item.Icon, group.Windows, _theme.Palette, anchorCenterX, pillTopY, SystemParameters.WorkArea);
    }

    private void RefreshPreview()
    {
        if (_previewItem is null || _previewWindow is not { IsVisible: true })
        {
            return;
        }

        var key = _previewItem.Key;
        DockItem? current = null;
        foreach (var item in _items)
        {
            if (item.Key.Equals(key, StringComparison.OrdinalIgnoreCase)
                && item.Group is { Windows.Count: > 0 }
                && item.Element is not null)
            {
                current = item;
                break;
            }
        }

        if (current?.Group is { } group)
        {
            ShowPreview(current, group);
        }
        else
        {
            HidePreview();
        }
    }

    private void HidePreview()
    {
        if (_previewShowTimer is not null)
        {
            _previewShowTimer.Stop();
        }

        if (_previewHideTimer is not null)
        {
            _previewHideTimer.Stop();
        }

        _previewItem = null;
        _previewPointerInside = false;
        _previewWindow?.HidePreview();
    }

    private void ClearHover()
    {
        _tooltipTimer.Stop();
        _previewShowTimer.Stop();
        _hoveredElement = null;
        _tooltipIndex = -1;
        HideTooltip();
    }

    private void ShowTooltip()
    {
        if (_hoveredElement is null
            || _tooltipIndex < 0
            || _tooltipIndex >= Strip.Children.Count
            || !ReferenceEquals(Strip.Children[_tooltipIndex], _hoveredElement)
            || string.IsNullOrWhiteSpace(_hoveredElement.Label))
        {
            return;
        }

        TooltipText.Text = _hoveredElement.Label;
        TooltipLayer.Visibility = Visibility.Visible;
        UpdateTooltipPosition();

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        TooltipLayer.BeginAnimation(
            OpacityProperty,
            new DoubleAnimation(1, TimeSpan.FromMilliseconds(130)) { EasingFunction = ease });
        TooltipShift.BeginAnimation(
            TranslateTransform.YProperty,
            new DoubleAnimation(0, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
    }

    private void HideTooltip()
    {
        TooltipLayer.BeginAnimation(OpacityProperty, null);
        TooltipShift.BeginAnimation(TranslateTransform.YProperty, null);
        TooltipLayer.Visibility = Visibility.Collapsed;
    }

    private void UpdateTooltipPosition()
    {
        if (TooltipLayer.Visibility != Visibility.Visible
            || _tooltipIndex < 0
            || _tooltipIndex >= Strip.Children.Count
            || Strip.Children[_tooltipIndex] is not FrameworkElement { ActualWidth: > 0, ActualHeight: > 0 } element)
        {
            return;
        }

        TooltipBubble.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = TooltipBubble.DesiredSize;
        var origin = element.TranslatePoint(new Point(0, 0), this);
        var placement = DockPlacementInfo.Parse(_settingsStore.Settings.Dock.Position);
        if (DockPlacementInfo.IsVertical(placement))
        {
            TooltipArrow.Visibility = Visibility.Collapsed;
            var pillOrigin = Pill.TranslatePoint(new Point(0, 0), this);
            var centerY = origin.Y + element.ActualHeight / 2.0;
            var left = placement == DockPlacement.Left
                ? pillOrigin.X + Pill.ActualWidth + TooltipGap
                : pillOrigin.X - size.Width - TooltipGap;
            left = Math.Round(Math.Clamp(left, TooltipEdge, Math.Max(TooltipEdge, ActualWidth - size.Width - TooltipEdge)));
            var top = Math.Round(Math.Clamp(centerY - size.Height / 2.0, 2, Math.Max(2, ActualHeight - size.Height - 2)));
            Canvas.SetLeft(TooltipBubble, left);
            Canvas.SetTop(TooltipBubble, top);
            return;
        }

        TooltipArrow.Visibility = Visibility.Visible;
        var centerX = origin.X + element.ActualWidth / 2.0;
        var maxLeft = Math.Max(TooltipEdge, ActualWidth - size.Width - TooltipEdge);
        var bubbleLeft = Math.Round(Math.Clamp(centerX - size.Width / 2.0, TooltipEdge, maxLeft));
        var bubbleTop = Math.Round(Math.Max(2, origin.Y - size.Height - TooltipArrowHeight - TooltipGap));

        Canvas.SetLeft(TooltipBubble, bubbleLeft);
        Canvas.SetTop(TooltipBubble, bubbleTop);

        var arrowLeft = Math.Round(Math.Clamp(
            centerX - TooltipArrowWidth / 2.0,
            bubbleLeft + 8,
            Math.Max(bubbleLeft + 8, bubbleLeft + size.Width - TooltipArrowWidth - 8)));
        Canvas.SetLeft(TooltipArrow, arrowLeft);
        Canvas.SetTop(TooltipArrow, bubbleTop + size.Height - 1);
    }

    private void StartBounce(DockItem item)
    {
        if (item.Element is null || !_settingsStore.Settings.Dock.BounceOnLaunch)
        {
            return;
        }

        var index = Strip.IndexOf(item.Element);
        if (index < 0)
        {
            return;
        }

        _bounceChildIndex = index;
        _bounceStartSeconds = Environment.TickCount64 / 1000.0;
        StartAnimation();
    }

    private void UpdateTargetScales(double pointerOffset)
    {
        var dock = _settingsStore.Settings.Dock;
        var bases = Strip.BaseWidths();
        var spacing = EffectiveSpacing(bases);
        var influence = Math.Max(1.0, dock.IconSize * dock.InfluenceRadiusMultiplier);
        var target = DockLayout.ComputeScales(bases, spacing, pointerOffset, dock.MaxScale, influence);
        for (var i = 0; i < target.Length && i < Strip.Children.Count; i++)
        {
            if (DockStrip.IsSeparator(Strip.Children[i]))
            {
                target[i] = DockLayout.MinScale;
            }
        }

        if (_currentScales.Length != target.Length)
        {
            _currentScales = new double[target.Length];
            Array.Fill(_currentScales, DockLayout.MinScale);
        }

        _targetScales = target;
        StartAnimation();
    }

    private void StartAnimation()
    {
        if (_animating)
        {
            return;
        }

        _animating = true;
        _lastFrameSeconds = double.NaN;
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopAnimation()
    {
        ResetBounce();
        if (!_animating)
        {
            return;
        }

        _animating = false;
        _lastFrameSeconds = double.NaN;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void ResetBounce()
    {
        _bounceChildIndex = -1;
        Strip.BounceIndex = -1;
        Strip.BounceOffset = 0;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (_disposed || _currentScales.Length != _targetScales.Length)
        {
            StopAnimation();
            return;
        }

        var now = e is RenderingEventArgs args
            ? args.RenderingTime.TotalSeconds
            : Environment.TickCount64 / 1000.0;
        var deltaSeconds = double.IsNaN(_lastFrameSeconds)
            ? 1.0 / 60.0
            : Math.Clamp(now - _lastFrameSeconds, 0.001, 0.05);
        _lastFrameSeconds = now;

        var moving = false;
        for (var i = 0; i < _currentScales.Length; i++)
        {
            if (DockMotion.IsSettled(_currentScales[i], _targetScales[i]))
            {
                _currentScales[i] = _targetScales[i];
                continue;
            }

            _currentScales[i] = DockMotion.Step(_currentScales[i], _targetScales[i], deltaSeconds);
            moving = true;
        }

        var bouncing = false;
        if (_bounceChildIndex >= 0)
        {
            var elapsed = Environment.TickCount64 / 1000.0 - _bounceStartSeconds;
            var progress = elapsed / DockBounce.DurationSeconds;
            if (progress >= 1.0 || progress < 0)
            {
                ResetBounce();
            }
            else
            {
                bouncing = true;
                var dock = _settingsStore.Settings.Dock;
                Strip.BounceIndex = _bounceChildIndex;
                Strip.BounceOffset = DockBounce.Offset(progress, dock.IconSize * 0.6);
            }
        }

        ApplyLayout(_currentScales);

        if (!moving && !bouncing)
        {
            StopAnimation();
        }
    }

    private double[] CurrentOrUnitScales()
    {
        var count = Strip.Children.Count;
        if (_currentScales.Length == count)
        {
            return _currentScales;
        }

        var scales = new double[count];
        for (var i = 0; i < scales.Length; i++)
        {
            scales[i] = i < _currentScales.Length ? _currentScales[i] : DockLayout.MinScale;
        }

        return scales;
    }

    /// <summary>
    /// Opens the gaps between icons just enough to reach the configured minimum pill width,
    /// capped so a nearly empty Dock never turns into a sparse row of dots.
    /// </summary>
    private double EffectiveSpacing(IReadOnlyList<double> bases)
    {
        var dock = _settingsStore.Settings.Dock;
        var spacing = dock.Spacing;
        if (bases.Count < 2
            || dock.MinWidth <= 0
            || DockPlacementInfo.IsVertical(DockPlacementInfo.Parse(dock.Position)))
        {
            return spacing;
        }

        var content = 0.0;
        for (var i = 0; i < bases.Count; i++)
        {
            content += bases[i];
        }

        var spare = dock.MinWidth - 2 * dock.Padding - content;
        if (spare <= 0)
        {
            return spacing;
        }

        var needed = spare / (bases.Count - 1);
        var cap = spacing + 8;
        return Math.Clamp(needed, spacing, cap);
    }

    private void ApplyLayout(double[] scales)
    {
        var dock = _settingsStore.Settings.Dock;
        var placement = DockPlacementInfo.Parse(dock.Position);
        var vertical = DockPlacementInfo.IsVertical(placement);
        var bases = Strip.BaseWidths();
        var spacing = EffectiveSpacing(bases);
        var total = bases.Length > 0 ? DockLayout.TotalWidth(bases, scales, spacing) : 0;
        var pillThickness = dock.IconSize + TopPad + DotZone + BottomPad;
        var extraTop = (dock.MaxScale - 1.0) * dock.IconSize + TopSpare;
        var influence = Math.Max(1.0, dock.IconSize * dock.InfluenceRadiusMultiplier);
        var maxTotal = bases.Length > 0
            ? DockLayout.MaxScaledWidth(bases, spacing, dock.MaxScale, influence)
            : 0;

        // Reserve the Dock's strip before anchoring it so the physical screen edge (or the edge
        // of a visible taskbar) stays the reference, not the work area we are about to shrink.
        var band = UpdateDockAppBar(placement, pillThickness);
        var workArea = SystemParameters.WorkArea;
        var layoutDpi = VisualTreeHelper.GetDpi(this);
        var layoutScaleX = layoutDpi.DpiScaleX > 0 ? layoutDpi.DpiScaleX : 1.0;
        var layoutScaleY = layoutDpi.DpiScaleY > 0 ? layoutDpi.DpiScaleY : 1.0;
        var bottomAnchor = band is { } bottomBand ? bottomBand.Bottom / layoutScaleY : workArea.Bottom;
        var leftAnchor = band is { } leftBand ? leftBand.Left / layoutScaleX : workArea.Left;
        var rightAnchor = band is { } rightBand ? rightBand.Right / layoutScaleX : workArea.Right;

        double windowWidth;
        double windowHeight;
        double pillWidth;
        double pillHeight;
        double pillLeft;
        double pillTop;
        double maxPillWidth;
        double maxPillHeight;
        double dockedLeft;
        double dockedTop;

        if (!vertical)
        {
            // The window itself stays a fixed size for the current item count so per-frame hover
            // animation only re-arranges visuals. Fully transparent pixels of the layered window
            // pass mouse input through to windows underneath, so the spare width is harmless.
            var windowWidthBottom = 0.0;
            pillWidth = bases.Length > 0
                ? Math.Max(dock.MinWidth, total + 2 * dock.Padding)
                : dock.IconSize + 2 * dock.Padding;
            maxPillWidth = Math.Max(dock.MinWidth, maxTotal + 2 * dock.Padding);
            windowWidthBottom = Math.Max(160, maxPillWidth + 2 * ShadowSide + 8);
            pillHeight = pillThickness;
            pillLeft = (windowWidthBottom - pillWidth) / 2.0;
            pillTop = 0;
            windowHeight = pillHeight + extraTop + TooltipRoom + ShadowBottom;
            pillTop = windowHeight - ShadowBottom - pillHeight;
            maxPillHeight = pillHeight;
            dockedLeft = workArea.Left + (workArea.Width - windowWidthBottom) / 2.0;
            dockedTop = bottomAnchor - windowHeight - dock.BottomMargin + ShadowBottom;
            windowWidth = windowWidthBottom;
        }
        else
        {
            // Side Dock: icons stack vertically, the pill hugs the left or right edge, and the
            // window extends onto the desktop side for magnification, tooltips and window previews.
            var minLength = dock.MinWidth > 0 ? Math.Min(dock.MinWidth, 260) : 0;
            pillHeight = bases.Length > 0
                ? Math.Max(minLength, total + 2 * dock.Padding)
                : dock.IconSize + 2 * dock.Padding;
            maxPillHeight = Math.Max(minLength, maxTotal + 2 * dock.Padding);
            pillWidth = pillThickness;
            maxPillWidth = pillThickness;
            windowWidth = Math.Max(200, pillThickness + extraTop + SideTooltipRoom + 2 * ShadowSide);
            windowHeight = maxPillHeight + 2 * ShadowSide + 8;
            pillLeft = placement == DockPlacement.Left
                ? ShadowSide
                : windowWidth - ShadowSide - pillThickness;
            pillTop = (windowHeight - pillHeight) / 2.0;
            dockedLeft = placement == DockPlacement.Left
                ? leftAnchor - ShadowSide + dock.BottomMargin
                : rightAnchor + ShadowSide - dock.BottomMargin - windowWidth;
            dockedTop = workArea.Top + (workArea.Height - windowHeight) / 2.0;
        }

        if (double.IsNaN(Width) || Math.Abs(Width - windowWidth) > 0.01 || Math.Abs(Height - windowHeight) > 0.01)
        {
            Width = windowWidth;
            Height = windowHeight;
        }

        Pill.HorizontalAlignment = HorizontalAlignment.Left;
        Pill.VerticalAlignment = VerticalAlignment.Top;
        Pill.Width = pillWidth;
        Pill.Height = pillHeight;
        Pill.Margin = new Thickness(pillLeft, pillTop, 0, 0);
        Pill.CornerRadius = new CornerRadius(dock.CornerRadius);
        PillSheen.CornerRadius = new CornerRadius(Math.Max(0, dock.CornerRadius - 1));

        ShadowShape.HorizontalAlignment = HorizontalAlignment.Left;
        ShadowShape.VerticalAlignment = VerticalAlignment.Top;
        ShadowShape.Width = pillWidth;
        ShadowShape.Height = pillHeight;
        ShadowShape.Margin = new Thickness(pillLeft, pillTop, 0, 0);
        ShadowShape.CornerRadius = new CornerRadius(dock.CornerRadius);

        UpdateShadowClip(windowWidth, windowHeight, pillLeft, pillTop, pillWidth, pillHeight, dock.CornerRadius);

        Strip.Margin = vertical ? new Thickness(0) : new Thickness(0, 0, 0, ShadowBottom);
        Strip.Placement = placement;
        Strip.PillLeft = pillLeft;
        Strip.PillThickness = pillThickness;
        Strip.IconSize = dock.IconSize;
        Strip.Spacing = spacing;
        Strip.BottomPadding = BottomPad;
        Strip.ItemBottomOffset = DotZone;
        Strip.Scales = scales;

        _pillX = pillLeft;
        _pillY = pillTop;
        _pillW = pillWidth;
        _pillH = pillHeight;
        _maxPillW = maxPillWidth;
        _maxPillH = maxPillHeight;
        _dockedLeft = dockedLeft;
        _dockedTop = dockedTop;
        UpdateWindowPosition();

        UpdateLayout();
        SyncBackdrop();
        UpdateTooltipPosition();
    }

    private void UpdateWindowPosition()
    {
        if (_disposed || double.IsNaN(Width) || double.IsNaN(Height))
        {
            return;
        }

        var placement = DockPlacementInfo.Parse(_settingsStore.Settings.Dock.Position);
        var left = _dockedLeft;
        var top = _dockedTop;
        if (_autoHidden)
        {
            switch (placement)
            {
                case DockPlacement.Left:
                    left -= Width;
                    break;
                case DockPlacement.Right:
                    left += Width;
                    break;
                default:
                    top += Height;
                    break;
            }
        }

        if (Math.Abs(Left - left) > 0.01)
        {
            Left = left;
        }

        if (Math.Abs(Top - top) > 0.01)
        {
            Top = top;
        }
    }

    /// <summary>
    /// Clips the shadow layer to a ring around the pill so the soft shadow only spills outside
    /// the glass and never darkens the pill interior.
    /// </summary>
    private void UpdateShadowClip(
        double windowWidth,
        double windowHeight,
        double pillLeft,
        double pillTop,
        double pillWidth,
        double pillHeight,
        double radius)
    {
        var outer = new RectangleGeometry(new Rect(0, 0, windowWidth, windowHeight));
        var hole = new RectangleGeometry(new Rect(pillLeft, pillTop, pillWidth, pillHeight), radius, radius);
        var ring = new CombinedGeometry(GeometryCombineMode.Exclude, outer, hole);
        ring.Freeze();
        ShadowLayer.Clip = ring;
    }

    private ContextMenu BuildItemMenu(DockItem item)
    {
        var menu = new ContextMenu();
        TrackMenu(menu);

        if (item.IsLauncher)
        {
            AddMenuItem(menu, "Open Launchpad", _openLaunchpad);
            return menu;
        }

        if (item.IsFinder)
        {
            var finderGroup = item.Group ?? FindGroup(CreateFinderPin().MatchKey);
            if (finderGroup is not null)
            {
                var finderGroupKey = finderGroup.Key;
                AddWindowList(menu, finderGroup, finderGroupKey);
            }

            AddMenuItem(menu, "Open new Finder window", LaunchNewFinderWindow);
            if (finderGroup is not null)
            {
                var finderGroupKey = finderGroup.Key;
                AddMenuItem(menu, "Close window", () =>
                {
                    var current = FindGroup(finderGroupKey);
                    if (current is not null)
                    {
                        _tracker.CloseWindow(_tracker.GetTargetHandle(current));
                    }
                });

                if (finderGroup.Windows.Count > 1)
                {
                    AddMenuItem(menu, "Close all windows", () => CloseAllWindows(finderGroupKey));
                }
            }

            return menu;
        }

        if (item.IsTrash)
        {
            AddMenuItem(menu, "Open Recycle Bin", RecycleBinService.Open);
            var empty = new MenuItem
            {
                Header = "Empty Recycle Bin",
                IsEnabled = RecycleBinService.HasItems(),
            };
            empty.Click += (_, _) =>
            {
                if (ConfirmDialog.Ask(
                        _theme,
                        "Empty the Recycle Bin?",
                        "The items in the Recycle Bin will be permanently deleted.",
                        "Empty",
                        destructive: true))
                {
                    RecycleBinService.Empty();
                    RebuildItems(force: false);
                }
            };
            menu.Items.Add(empty);
            return menu;
        }

        if (item.IsWindowItem && item.Window is { } window)
        {
            var handle = window.Handle;
            AddMenuItem(menu, "Restore", () => _tracker.ActivateWindow(handle));
            AddMenuItem(menu, "Close window", () => _tracker.CloseWindow(handle));
            if (_settingsStore.Settings.Dock.ShowMinimizedWindows)
            {
                menu.Items.Add(new Separator());
                AddMenuItem(menu, "Hide minimized windows", () =>
                {
                    _settingsStore.Settings.Dock.ShowMinimizedWindows = false;
                    SaveSettings();
                    RebuildItems(force: true);
                });
            }

            return menu;
        }

        if (item.Pin is { } pin)
        {
            var kind = item.PinKind;
            if (kind == DockPinKind.Folder || kind == DockPinKind.File)
            {
                AddMenuItem(menu, kind == DockPinKind.Folder ? "Open Folder" : "Open", () =>
                {
                    ShellLauncher.Launch(pin);
                    _tracker.Refresh();
                });
                if (kind == DockPinKind.Folder)
                {
                    AddMenuItem(menu, "Show contents", () => ShowFolderStack(item, pin));
                }

                menu.Items.Add(new Separator());
                AddIconLookMenu(menu, pin);
                AddMenuItem(menu, "Unpin from Dock", () => Unpin(pin));
                return menu;
            }

            var group = item.Group ?? PinMatcher.FindGroup(pin, _tracker.Groups);
            if (group is not null)
            {
                AddWindowList(menu, group, group.Key);
            }

            AddMenuItem(menu, "Open new window", () => ShellLauncher.Launch(pin));

            if (group is not null)
            {
                var groupKey = group.Key;
                AddMenuItem(menu, "Close window", () =>
                {
                    var current = FindGroup(groupKey);
                    if (current is not null)
                    {
                        _tracker.CloseWindow(_tracker.GetTargetHandle(current));
                    }
                });

                if (group.Windows.Count > 1)
                {
                    AddMenuItem(menu, "Close all windows", () => CloseAllWindows(groupKey));
                }
            }

            menu.Items.Add(new Separator());
            AddIconLookMenu(menu, pin);
            AddMenuItem(menu, "Unpin from Dock", () => Unpin(pin));
        }
        else if (item.Group is { } group)
        {
            var key = group.Key;
            AddWindowList(menu, group, key);
            if (FindCatalogEntry(group) is not null)
            {
                AddMenuItem(menu, "Pin to Dock", () => PinGroup(key));
            }

            AddMenuItem(menu, "Close window", () =>
            {
                var current = FindGroup(key);
                if (current is not null)
                {
                    _tracker.CloseWindow(_tracker.GetTargetHandle(current));
                }
            });

            if (group.Windows.Count > 1)
            {
                AddMenuItem(menu, "Close all windows", () => CloseAllWindows(key));
            }

            menu.Items.Add(new Separator());
            AddMenuItem(menu, "Exit Harbor", ExitHarbor);
        }

        return menu;
    }

    private ContextMenu BuildBackgroundMenu()
    {
        var menu = new ContextMenu();
        TrackMenu(menu);
        AddMenuItem(menu, "Open Launchpad", _openLaunchpad);
        menu.Items.Add(new Separator());

        var positionMenu = new MenuItem { Header = "Dock Position" };
        var positionBottom = new MenuItem { Header = "Bottom", IsCheckable = true };
        var positionLeft = new MenuItem { Header = "Left", IsCheckable = true };
        var positionRight = new MenuItem { Header = "Right", IsCheckable = true };
        positionBottom.Click += (_, _) => ApplyDockPosition("bottom");
        positionLeft.Click += (_, _) => ApplyDockPosition("left");
        positionRight.Click += (_, _) => ApplyDockPosition("right");
        positionMenu.Items.Add(positionBottom);
        positionMenu.Items.Add(positionLeft);
        positionMenu.Items.Add(positionRight);
        menu.Items.Add(positionMenu);

        var autoHide = new MenuItem { Header = "Auto-hide Dock", IsCheckable = true };
        autoHide.Click += (_, _) =>
        {
            _settingsStore.Settings.Dock.AutoHide = autoHide.IsChecked;
            SaveSettings();
            _autoHideLastKeep = Environment.TickCount64;
            UpdateAutoHideTimer();
        };
        menu.Items.Add(autoHide);

        var smartHide = new MenuItem { Header = "Smart Hide (when no window overlaps)", IsCheckable = true };
        smartHide.Click += (_, _) =>
        {
            _settingsStore.Settings.Dock.SmartHide = smartHide.IsChecked;
            SaveSettings();
            _autoHideLastKeep = Environment.TickCount64;
            UpdateAutoHideTimer();
        };
        menu.Items.Add(smartHide);

        menu.Items.Add(new Separator());

        var minimized = new MenuItem { Header = "Show minimized windows in Dock", IsCheckable = true };
        minimized.Click += (_, _) =>
        {
            _settingsStore.Settings.Dock.ShowMinimizedWindows = minimized.IsChecked;
            SaveSettings();
            RebuildItems(force: true);
        };
        menu.Items.Add(minimized);

        var badges = new MenuItem { Header = "Show unread badges", IsCheckable = true };
        badges.Click += (_, _) =>
        {
            _settingsStore.Settings.Dock.ShowBadges = badges.IsChecked;
            SaveSettings();
            RebuildItems(force: false);
        };
        menu.Items.Add(badges);

        var dots = new MenuItem { Header = "Show running indicators", IsCheckable = true };
        dots.Click += (_, _) =>
        {
            _settingsStore.Settings.Dock.ShowDots = dots.IsChecked;
            SaveSettings();
            RebuildItems(force: false);
        };
        menu.Items.Add(dots);

        var stacks = new MenuItem { Header = "Folder stacks", IsCheckable = true };
        stacks.Click += (_, _) =>
        {
            _settingsStore.Settings.Dock.EnableStacks = stacks.IsChecked;
            SaveSettings();
        };
        menu.Items.Add(stacks);

        var bounce = new MenuItem { Header = "Bounce on launch", IsCheckable = true };
        bounce.Click += (_, _) =>
        {
            _settingsStore.Settings.Dock.BounceOnLaunch = bounce.IsChecked;
            SaveSettings();
        };
        menu.Items.Add(bounce);

        menu.Items.Add(new Separator());
        AddMenuItem(menu, "Reload apps", () =>
        {
            _catalog.Load();
            RebuildItems(force: true);
        });
        AddMenuItem(menu, "Open settings file", () => ShellLauncher.Launch(_settingsStore.FilePath, null, null));

        _startWithWindowsItem = new MenuItem
        {
            Header = "Start with Windows",
            IsCheckable = true,
        };
        _startWithWindowsItem.Click += (_, _) => _setStartWithWindows(_startWithWindowsItem.IsChecked);
        menu.Items.Add(_startWithWindowsItem);
        menu.Opened += (_, _) =>
        {
            var dock = _settingsStore.Settings.Dock;
            var placement = DockPlacementInfo.Parse(dock.Position);
            positionBottom.IsChecked = placement == DockPlacement.Bottom;
            positionLeft.IsChecked = placement == DockPlacement.Left;
            positionRight.IsChecked = placement == DockPlacement.Right;
            autoHide.IsChecked = dock.AutoHide;
            smartHide.IsChecked = dock.SmartHide;
            smartHide.IsEnabled = dock.AutoHide;
            minimized.IsChecked = dock.ShowMinimizedWindows;
            badges.IsChecked = dock.ShowBadges;
            dots.IsChecked = dock.ShowDots;
            stacks.IsChecked = dock.EnableStacks;
            bounce.IsChecked = dock.BounceOnLaunch;
            if (_startWithWindowsItem is not null)
            {
                _startWithWindowsItem.IsChecked = _getStartWithWindows();
            }
        };

        menu.Items.Add(new Separator());
        AddMenuItem(menu, "Exit Harbor", ExitHarbor);
        return menu;
    }

    private void TrackMenu(ContextMenu menu)
    {
        menu.Opened += (_, _) =>
        {
            _openMenuCount++;
            _autoHideLastKeep = Environment.TickCount64;
        };
        menu.Closed += (_, _) =>
        {
            _openMenuCount = Math.Max(0, _openMenuCount - 1);
            _autoHideLastKeep = Environment.TickCount64;
        };
    }

    private void AddIconLookMenu(ContextMenu menu, PinnedApp pin)
    {
        var lookMenu = new MenuItem { Header = "Icon look" };
        var options = new (string Label, string Value)[]
        {
            ("Automatic (Big Sur)", ""),
            ("WhiteSur (White)", "white"),
            ("Dark", "dark"),
            ("Brand colour", "brand"),
            ("Original Windows icon", "original"),
        };

        var items = new List<(MenuItem Item, string Value)>();
        foreach (var (label, value) in options)
        {
            var entry = new MenuItem { Header = label, IsCheckable = true };
            var chosen = value;
            entry.Click += (_, _) => SetPinLook(pin, chosen);
            lookMenu.Items.Add(entry);
            items.Add((entry, value));
        }

        lookMenu.SubmenuOpened += (_, _) =>
        {
            var current = NormalizeIconLook(pin.IconLook);
            foreach (var (entry, value) in items)
            {
                entry.IsChecked = current.Equals(value, StringComparison.OrdinalIgnoreCase);
            }
        };
        menu.Items.Add(lookMenu);
    }

    private static string NormalizeIconLook(string? look)
    {
        if (string.IsNullOrWhiteSpace(look))
        {
            return "";
        }

        return look.Trim().ToLowerInvariant() switch
        {
            "white" or "dark" or "brand" or "original" => look.Trim().ToLowerInvariant(),
            _ => "",
        };
    }

    private void SetPinLook(PinnedApp pin, string look)
    {
        var list = _settingsStore.Settings.PinnedApps;
        var index = list.FindIndex(p =>
            ReferenceEquals(p, pin)
            || (pin.Id.Length > 0 && p.Id.Equals(pin.Id, StringComparison.OrdinalIgnoreCase))
            || p.MatchKey.Equals(pin.MatchKey, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return;
        }

        var current = NormalizeIconLook(list[index].IconLook);
        if (current.Equals(look, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        list[index] = list[index] with { IconLook = look };
        SaveSettings();
        RebuildItems(force: false);
    }

    private void ApplyDockPosition(string position)
    {
        var dock = _settingsStore.Settings.Dock;
        var parsed = DockPlacementInfo.Format(DockPlacementInfo.Parse(position));
        if (dock.Position.Equals(parsed, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        dock.Position = parsed;
        dock.Normalize();
        SaveSettings();
        ResetHoverState();
        RebuildItems(force: true);
        UpdateAutoHideTimer();
    }

    private static void AddMenuItem(ContextMenu menu, string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private AppWindowGroup? FindGroup(string key)
        => _tracker.Groups.FirstOrDefault(g => g.Key.Equals(key, StringComparison.OrdinalIgnoreCase));

    private static PinnedApp CreateFinderPin()
    {
        var exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        return new PinnedApp
        {
            Id = ExplorerPinId,
            Name = "File Explorer",
            TargetPath = exe,
            IconPath = exe,
        };
    }

    private static void LaunchNewFinderWindow() => ShellLauncher.Launch(CreateFinderPin());

    private AppEntry? FindCatalogEntry(AppWindowGroup group)
    {
        var exe = group.Windows.Count > 0 ? group.Windows[0].ExecutablePath : "";
        var entry = _catalog.FindForExecutable(exe);
        if (entry is null && WindowFilter.IsFrameKey(group.Key))
        {
            entry = _catalog.FindByName(group.DisplayName);
        }

        return entry;
    }

    private void CloseAllWindows(string key)
    {
        var current = FindGroup(key);
        if (current is null)
        {
            return;
        }

        foreach (var window in current.Windows.ToArray())
        {
            _tracker.CloseWindow(window.Handle);
        }
    }

    private void PinGroup(string key)
    {
        var group = FindGroup(key);
        if (group is null || group.Windows.Count == 0)
        {
            return;
        }

        var entry = FindCatalogEntry(group);
        if (entry is null)
        {
            return;
        }

        var pin = entry.ToPinned();
        if (_settingsStore.Settings.PinnedApps.Any(p => PinMatcher.FindGroup(p, [group]) is not null))
        {
            return;
        }

        _settingsStore.Settings.PinnedApps.Add(pin);
        SaveSettings();
        RebuildItems(force: false);
    }

    private void Unpin(PinnedApp pin)
    {
        var removed = _settingsStore.Settings.PinnedApps.RemoveAll(p =>
            p.Id.Equals(pin.Id, StringComparison.OrdinalIgnoreCase)
            || p.MatchKey.Equals(pin.MatchKey, StringComparison.OrdinalIgnoreCase));
        if (removed == 0)
        {
            return;
        }

        SaveSettings();
        RebuildItems(force: false);
    }

    private void SaveSettings()
    {
        try
        {
            _settingsStore.Save();
        }
        catch (Exception ex)
        {
            Log.Warn("Could not save settings", ex);
        }
    }

    private void ExitHarbor()
    {
        Application.Current.Shutdown();
    }

    private void UpdateAutoHideTimer()
    {
        if (_disposed || _autoHideTimer is null)
        {
            return;
        }

        var autoHideEnabled = _settingsStore.Settings.Dock.AutoHide;
        if (autoHideEnabled)
        {
            if (!_autoHideTimer.IsEnabled)
            {
                _autoHideTimer.Start();
            }

            OnAutoHideTick();
        }
        else
        {
            _autoHideTimer.Stop();
            SetAutoHidden(false);
        }

        // Turning auto-hide on removes the AppBar reservation (overlay mode); turning it off
        // re-reserves the strip and forces maximized windows back above the Dock.
        RefreshPlacement();
    }

    private void OnAutoHideTick()
    {
        if (_disposed)
        {
            return;
        }

        var dock = _settingsStore.Settings.Dock;
        if (!dock.AutoHide)
        {
            SetAutoHidden(false);
            return;
        }

        if (Visibility != Visibility.Visible || _tracker.IsFullscreen || _suppressed)
        {
            if (_autoHidden)
            {
                SetAutoHidden(false);
            }

            return;
        }

        var placement = DockPlacementInfo.Parse(dock.Position);
        var workArea = SystemParameters.WorkArea;
        var pillLeft = _dockedLeft + _pillX;
        var pillTop = _dockedTop + _pillY;

        var cursorAtEdge = false;
        if (NativeMethods.GetCursorPos(out var cursor))
        {
            var cursorDip = DeviceToDip(new Point(cursor.X, cursor.Y));
            var edgeSpan = placement switch
            {
                DockPlacement.Left => new PixelRect(workArea.Left, pillTop, 1, _pillH),
                DockPlacement.Right => new PixelRect(workArea.Right, pillTop, 1, _pillH),
                _ => new PixelRect(pillLeft, workArea.Bottom, _pillW, 1),
            };
            cursorAtEdge = DockAutoHide.IsCursorAtEdge(cursorDip.X, cursorDip.Y, edgeSpan, placement, tolerance: 4);
        }

        var hovering = IsMouseOver || Root.IsMouseOver || _hoveredElement is not null;
        var dragging = _dragItem is not null;
        var menuOpen = _openMenuCount > 0;
        var previewOpen = _previewItem is not null || _previewWindow is { IsVisible: true };

        var dockRect = new PixelRect(pillLeft, pillTop, _pillW, _pillH);
        var visibleWindows = new List<PixelRect>();
        foreach (var group in _tracker.Groups)
        {
            foreach (var window in group.Windows)
            {
                if (!window.IsVisible || window.IsCloaked || window.IsMinimized)
                {
                    continue;
                }

                var rect = PixelRectToDip(window.Bounds);
                if (rect.Width > 0 && rect.Height > 0)
                {
                    visibleWindows.Add(rect);
                }
            }
        }

        var overlapped = DockAutoHide.AnyOverlap(dockRect, visibleWindows);
        var desktopForeground = IsDesktopForeground();
        var keep = DockAutoHide.ShouldKeepVisible(
            hovering,
            dragging,
            menuOpen,
            previewOpen,
            cursorAtEdge,
            dock.SmartHide,
            overlapped,
            desktopForeground);

        var now = Environment.TickCount64;
        if (keep)
        {
            _autoHideLastKeep = now;
            SetAutoHidden(false);
            return;
        }

        if (_autoHidden || now - _autoHideLastKeep >= AutoHideDelayMs)
        {
            SetAutoHidden(true);
        }
    }

    private void SetAutoHidden(bool hidden)
    {
        if (_autoHidden == hidden)
        {
            return;
        }

        _autoHidden = hidden;
        if (hidden)
        {
            ResetHoverState();
            HideTooltip();
            HidePreview();
        }

        UpdateWindowPosition();
        SyncBackdrop();
        if (!hidden)
        {
            // A revealed Dock must win over any always-on-top window that claimed the edge.
            EnsureTopmost();
        }
    }

    private Point DeviceToDip(Point devicePoint)
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is { } target)
        {
            return target.TransformFromDevice.Transform(devicePoint);
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        return new Point(devicePoint.X / dpi.DpiScaleX, devicePoint.Y / dpi.DpiScaleY);
    }

    private PixelRect PixelRectToDip(PixelRect deviceRect)
    {
        var topLeft = DeviceToDip(new Point(deviceRect.Left, deviceRect.Top));
        var bottomRight = DeviceToDip(new Point(deviceRect.Right, deviceRect.Bottom));
        return new PixelRect(topLeft.X, topLeft.Y, bottomRight.X - topLeft.X, bottomRight.Y - topLeft.Y);
    }

    private static bool IsDesktopForeground()
    {
        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == nint.Zero)
        {
            return true;
        }

        var builder = new StringBuilder(128);
        NativeMethods.GetClassName(foreground, builder, builder.Capacity);
        var className = builder.ToString();
        return className.Equals("Progman", StringComparison.OrdinalIgnoreCase)
            || className.Equals("WorkerW", StringComparison.OrdinalIgnoreCase)
            || className.Equals("Shell_TrayWnd", StringComparison.OrdinalIgnoreCase)
            || className.Equals("Shell_SecondaryTrayWnd", StringComparison.OrdinalIgnoreCase);
    }

    private void OnWindowDragEnter(object sender, DragEventArgs e) => HandleWindowDragOver(e);

    private void OnWindowDragOver(object sender, DragEventArgs e) => HandleWindowDragOver(e);

    private static void HandleWindowDragOver(DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
            ? DragDropEffects.Copy
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnWindowDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0)
        {
            return;
        }

        var added = false;
        foreach (var path in files)
        {
            added |= AddDroppedPath(path);
        }

        if (added)
        {
            SaveSettings();
            RebuildItems(force: true);
            _tracker.Refresh();
        }
    }

    private bool AddDroppedPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var expanded = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        if (!File.Exists(expanded) && !Directory.Exists(expanded))
        {
            return false;
        }

        PinnedApp pin;
        if (expanded.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) && File.Exists(expanded))
        {
            var shortcut = ShortcutResolver.Resolve(expanded);
            if (shortcut is not null)
            {
                var shownName = Path.GetFileNameWithoutExtension(expanded);
                pin = DockDrop.CreatePin(
                    shortcut.TargetPath,
                    string.IsNullOrWhiteSpace(shownName) ? null : shownName,
                    shortcut.Arguments,
                    shortcut.WorkingDirectory,
                    shortcut.IconPath,
                    shortcut.IconIndex);
            }
            else
            {
                pin = DockDrop.CreatePin(expanded);
            }
        }
        else
        {
            pin = DockDrop.CreatePin(expanded);
        }

        var pins = _settingsStore.Settings.PinnedApps;
        var duplicate = pins.Any(p =>
            p.Id.Equals(pin.Id, StringComparison.OrdinalIgnoreCase)
            || p.MatchKey.Equals(pin.MatchKey, StringComparison.OrdinalIgnoreCase));
        if (duplicate)
        {
            return false;
        }

        pins.Add(pin);
        return true;
    }

    private sealed class DockItem
    {
        public string Key { get; init; } = "";
        public string Name { get; set; } = "";
        public bool IsTrash { get; set; }
        public bool IsFinder { get; set; }
        public bool IsLauncher { get; set; }
        public bool IsWindowItem { get; set; }
        public DockPinKind PinKind { get; set; }
        public WindowInfo? Window { get; set; }
        public string WindowGroupKey { get; set; } = "";
        public PinnedApp? Pin { get; set; }
        public AppWindowGroup? Group { get; set; }
        public ImageSource? Icon { get; set; }
        public DockItemElement? Element { get; set; }
    }
}
