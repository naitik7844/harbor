using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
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

    private HwndSource? _source;
    private MenuItem? _startWithWindowsItem;
    private double[] _currentScales = [];
    private double[] _targetScales = [];
    private double _pillX;
    private double _pillY;
    private double _pillW;
    private double _pillH;
    private double _maxPillW;
    private double _backdropCaptureWidthDip;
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
    private double _dragGrabOffsetX;
    private bool _deferredRebuild;
    private DropShadowEffect? _dragShadow;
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

        SourceInitialized += OnSourceInitialized;
        Closed += (_, _) => Dispose();
        _tracker.Changed += OnTrackerChanged;
        _theme.Changed += OnThemeChanged;
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;
        ContextMenuOpening += OnContextMenuOpening;
        ContextMenu = BuildBackgroundMenu();

        ApplyTheme();
        RebuildItems(force: true);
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
        SyncBackdrop();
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

    /// <summary>Re-centres the Dock on the work area after a resolution, scale or taskbar change.</summary>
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

            // The backdrop is captured for the widest pill this Dock row can reach, so hovering
            // and re-arranging never tears down the capture; show the slice behind the current
            // (possibly magnified) pill width.
            var captureWidth = _backdropCaptureWidthDip;
            var viewbox = captureWidth > 0 && _pillW > 0 && _pillW < captureWidth
                ? new Rect((captureWidth - _pillW) / (2 * captureWidth), 0, _pillW / captureWidth, 1)
                : new Rect(0, 0, 1, 1);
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

        if (!_theme.Palette.UseAcrylic || Visibility != Visibility.Visible || _source is null || _pillW <= 0 || _pillH <= 0)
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
        // Capture the widest envelope the pill can take for this row, centred on the pill. Hover
        // magnification changes the pill width every animation frame, so keying the capture to the
        // envelope keeps the magnifier window alive while ApplyPillBackground crops the live slice.
        var captureWidthDip = _maxPillW > _pillW ? _maxPillW : _pillW;
        var centerPixels = rect.Left + (int)Math.Round((_pillX + _pillW / 2.0) * scale);
        var pillWidth = (int)Math.Round(captureWidthDip * scale);
        var pillLeft = centerPixels - pillWidth / 2;
        var pillTop = rect.Top + (int)Math.Round(_pillY * scale);
        var pillHeight = (int)Math.Round(_pillH * scale);
        _backdropCaptureWidthDip = captureWidthDip;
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
        var margin = (int)Math.Ceiling(20 * scale);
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

            var group = PinMatcher.FindGroup(pin, groups, matched);
            if (group is not null)
            {
                matched.Add(group.Key);
            }

            var icon = ResolveIcon(pin.IconPath, pin.IconIndex, pin.TargetPath, pin.Name);
            next.Add(new DockItem
            {
                Key = pin.MatchKey,
                Name = pin.Name,
                Pin = pin,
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
                existing.Group = updated.Group;
                existing.Icon = updated.Icon;
                existing.IsTrash = updated.IsTrash;
                existing.IsFinder = updated.IsFinder;
                existing.IsLauncher = updated.IsLauncher;

                if (existing.Element is not null)
                {
                    existing.Element.Label = FormatDockLabel(existing.Name, existing.Group);
                    existing.Element.UpdateState(
                        existing.Icon,
                        existing.Group is not null,
                        existing.Group?.ActiveWindow is not null,
                        existing.Group?.Windows.Count ?? 1);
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

    private ImageSource ResolveIcon(string? iconPath, int iconIndex, string? targetPath, string fallbackName)
        => _icons.Resolve(iconPath, iconIndex, targetPath, fallbackName);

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

        if (item.Pin is { } pin)
        {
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

    private void OnRootMouseMove(object sender, MouseEventArgs e)
    {
        if (_items.Count == 0 || _dragItem is not null)
        {
            return;
        }

        var offset = e.GetPosition(this).X - ActualWidth / 2.0;
        UpdateTargetScales(offset);
        UpdateHover(e.GetPosition(Strip));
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
        var appCount = _items.Count - 3; // Finder + Launcher on the left, Recycle Bin on the right are fixed.
        if (childIndex < 2 || childIndex > 1 + appCount || appCount <= 0)
        {
            return;
        }

        ClearHover();
        ResetHoverState();

        _dragItem = item;
        _dragElement = element;
        _dragOriginalOrder = _items.GetRange(2, appCount);
        _dragGrabOffsetX = Strip.PointFromScreen(screenPoint).X - Strip.SlotCenterX(Strip.IndexOf(element));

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
        var moved = DragOrderChanged();
        FinishDragVisuals();
        _dragItem = null;
        _dragElement = null;

        if (moved)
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

    private static bool CanDragItem(DockItem item)
        => !item.IsFinder
            && !item.IsLauncher
            && !item.IsTrash
            && (item.Pin is not null || item.Group is not null);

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
        if (allowReorder)
        {
            // The app icons occupy child indices 2..Count-3 (Finder, Launchpad on the left;
            // separator and Recycle Bin on the right). All app slots are the same width and all
            // scales are frozen at 1 while dragging, so evenly spaced slot centres map the
            // pointer to a target slot directly.
            var appCount = Strip.Children.Count - 4;
            if (appCount > 0)
            {
                var firstCenter = Strip.SlotCenterX(2);
                var step = Strip.IconSize + EffectiveSpacing(Strip.BaseWidths());
                var targetApp = step > 0
                    ? (int)Math.Round((pointerInStrip.X - firstCenter) / step)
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

        var slotCenter = Strip.SlotCenterX(childIndex);
        var offsetX = pointerInStrip.X - _dragGrabOffsetX - slotCenter;
        const double lift = 3.0;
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
            translate.X = offsetX;
            translate.Y = -lift;
        }
    }

    private void MoveAppItem(int oldChildIndex, int newChildIndex)
    {
        if (oldChildIndex < 2
            || newChildIndex < 2
            || oldChildIndex >= _items.Count - 1
            || newChildIndex >= _items.Count - 1
            || oldChildIndex == newChildIndex)
        {
            return;
        }

        var item = _items[oldChildIndex];
        if (item.Element is null)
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
            Panel.SetZIndex(element, 0);
        }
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
        UpdateTargetScales(local.X - ActualWidth / 2.0);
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

        var center = element.TranslatePoint(new Point(element.ActualWidth / 2.0, 0), this);
        var anchorCenterX = Left + center.X;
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
        var centerX = origin.X + element.ActualWidth / 2.0;
        var maxLeft = Math.Max(TooltipEdge, ActualWidth - size.Width - TooltipEdge);
        var left = Math.Round(Math.Clamp(centerX - size.Width / 2.0, TooltipEdge, maxLeft));
        var top = Math.Round(Math.Max(2, origin.Y - size.Height - TooltipArrowHeight - TooltipGap));

        Canvas.SetLeft(TooltipBubble, left);
        Canvas.SetTop(TooltipBubble, top);

        var arrowLeft = Math.Round(Math.Clamp(
            centerX - TooltipArrowWidth / 2.0,
            left + 8,
            Math.Max(left + 8, left + size.Width - TooltipArrowWidth - 8)));
        Canvas.SetLeft(TooltipArrow, arrowLeft);
        Canvas.SetTop(TooltipArrow, top + size.Height - 1);
    }

    private void StartBounce(DockItem item)
    {
        if (item.Element is null)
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
        if (bases.Count < 2 || dock.MinWidth <= 0)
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
        var bases = Strip.BaseWidths();
        var spacing = EffectiveSpacing(bases);
        var total = bases.Length > 0 ? DockLayout.TotalWidth(bases, scales, spacing) : 0;
        var pillHeight = dock.IconSize + TopPad + DotZone + BottomPad;
        var extraTop = (dock.MaxScale - 1.0) * dock.IconSize + TopSpare;

        // The window itself stays a fixed size for the current item count so per-frame hover
        // animation only re-arranges visuals. Fully transparent pixels of the layered window
        // pass mouse input through to windows underneath, so the spare width is harmless. The
        // side/bottom margins leave room for the soft shadow, the top spare for magnified icons
        // and the tooltip room for the name bubble that sits above the hovered icon.
        var influence = Math.Max(1.0, dock.IconSize * dock.InfluenceRadiusMultiplier);
        var maxTotal = bases.Length > 0
            ? DockLayout.MaxScaledWidth(bases, spacing, dock.MaxScale, influence)
            : 0;
        var maxPillWidth = Math.Max(dock.MinWidth, maxTotal + 2 * dock.Padding);
        var windowWidth = Math.Max(160, maxPillWidth + 2 * ShadowSide + 8);
        var windowHeight = pillHeight + extraTop + TooltipRoom + ShadowBottom;

        if (double.IsNaN(Width) || Math.Abs(Width - windowWidth) > 0.01 || Math.Abs(Height - windowHeight) > 0.01)
        {
            Width = windowWidth;
            Height = windowHeight;
        }

        var pillWidth = bases.Length > 0
            ? Math.Max(dock.MinWidth, total + 2 * dock.Padding)
            : dock.IconSize + 2 * dock.Padding;

        Pill.Width = pillWidth;
        Pill.Height = pillHeight;
        Pill.Margin = new Thickness(0, 0, 0, ShadowBottom);
        Pill.CornerRadius = new CornerRadius(dock.CornerRadius);
        PillSheen.CornerRadius = new CornerRadius(Math.Max(0, dock.CornerRadius - 1));

        ShadowShape.Width = pillWidth;
        ShadowShape.Height = pillHeight;
        ShadowShape.Margin = new Thickness(0, 0, 0, ShadowBottom);
        ShadowShape.CornerRadius = new CornerRadius(dock.CornerRadius);

        var pillLeft = (windowWidth - pillWidth) / 2.0;
        var pillTop = windowHeight - ShadowBottom - pillHeight;
        UpdateShadowClip(windowWidth, windowHeight, pillLeft, pillTop, pillWidth, pillHeight, dock.CornerRadius);

        Strip.Margin = new Thickness(0, 0, 0, ShadowBottom);
        Strip.IconSize = dock.IconSize;
        Strip.Spacing = spacing;
        Strip.BottomPadding = BottomPad;
        Strip.ItemBottomOffset = DotZone;
        Strip.Scales = scales;

        // Anchor the glass pill (not the window edge) the configured margin above the work-area
        // bottom; the shadow margin below the pill may run past the screen edge like a real Dock.
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Left + (workArea.Width - windowWidth) / 2.0;
        Top = workArea.Bottom - windowHeight - dock.BottomMargin + ShadowBottom;

        _pillX = pillLeft;
        _pillY = pillTop;
        _pillW = pillWidth;
        _pillH = pillHeight;
        _maxPillW = maxPillWidth;

        UpdateLayout();
        SyncBackdrop();
        UpdateTooltipPosition();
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

        if (item.Pin is { } pin)
        {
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
        AddMenuItem(menu, "Open Launchpad", _openLaunchpad);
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
            if (_startWithWindowsItem is not null)
            {
                _startWithWindowsItem.IsChecked = _getStartWithWindows();
            }
        };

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

    private sealed class DockItem
    {
        public string Key { get; init; } = "";
        public string Name { get; set; } = "";
        public bool IsTrash { get; set; }
        public bool IsFinder { get; set; }
        public bool IsLauncher { get; set; }
        public PinnedApp? Pin { get; set; }
        public AppWindowGroup? Group { get; set; }
        public ImageSource? Icon { get; set; }
        public DockItemElement? Element { get; set; }
    }
}
