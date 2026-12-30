using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Harbor.App.Controls;
using Harbor.App.Interop;
using Harbor.App.Services;
using Harbor.Core;

namespace Harbor.App;

/// <summary>
/// Full work-area app launcher: search, a paged icon grid, arrow-key navigation and Enter to
/// launch. Reuses the same Start-menu catalogue as the dock.
/// </summary>
public partial class LaunchpadWindow : Window, IDisposable
{
    private static readonly Brush ActiveDotBrush = Frozen(Color.FromArgb((byte)0xF2, 255, 255, 255));
    private static readonly Brush InactiveDotBrush = Frozen(Color.FromArgb((byte)0x59, 255, 255, 255));

    private readonly AppCatalogService _catalog;
    private readonly WindowTrackerService _tracker;
    private readonly IconService _icons;
    private readonly List<LaunchpadItem> _all = [];
    private readonly List<LaunchpadItem> _visible = [];

    private LaunchpadGrid _grid = new(7, 5);
    private double _iconSize = 72;
    private int _preferredColumns = 7;
    private int _page;
    private int _selected = -1;
    private int _loadedCatalogVersion = -1;
    private int _warmIndex;
    private bool _prewarmScheduled;
    private long _ignoreBackdropUntil;
    private bool _allowClose;
    private bool _disposed;

    public LaunchpadWindow(AppCatalogService catalog, WindowTrackerService tracker, IconService icons)
    {
        _catalog = catalog;
        _tracker = tracker;
        _icons = icons;

        InitializeComponent();
        Activated += (_, _) =>
        {
            if (IsVisible)
            {
                FocusSearch();
            }
        };
        SystemParameters.StaticPropertyChanged += OnSystemParametersChanged;

        // Warm the catalogue and shell icon cache on background dispatcher slices so the first
        // Launchpad open does not pay for scanning Start-menu shortcuts or extracting 90+ icons.
        SchedulePrewarm();
    }

    public bool IsOpen => IsVisible;

    /// <summary>Raised after Launchpad hides itself so the shell can show the dock and top bar again.</summary>
    public event Action? Dismissed;

    public void ShowOverlay(AppCatalogService catalog, LauncherSettings settings)
    {
        _ = catalog;
        _iconSize = settings.IconSize;
        _preferredColumns = settings.Columns;

        LoadEntries();
        ApplyBackdrop(settings.BlurBackdrop);

        PositionToWorkArea();

        if (!IsVisible)
        {
            if (SearchBox.Text.Length > 0)
            {
                SearchBox.Text = "";
            }

            // A tray double-click can arrive as two left clicks (see TrayIconService). Ignore backdrop
            // clicks for a moment so the trailing click of that double-click cannot dismiss the overlay.
            _ignoreBackdropUntil = Environment.TickCount64 + 400;
            Show();
        }

        UpdateLayout();
        RefreshResults(resetSelection: true);
        BringToFront();
    }

    public void BringToFront()
    {
        if (!IsVisible)
        {
            return;
        }

        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
        ForceForeground();
        FocusSearch();
    }

    /// <summary>
    /// Activate() goes through SetForegroundWindow, which Windows refuses when the request comes
    /// from a background process (for example when a second Harbor.exe launch asked this instance
    /// to open Launchpad). Attach to the current foreground thread so typing lands in the search box.
    /// </summary>
    private void ForceForeground()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == nint.Zero || NativeMethods.GetForegroundWindow() == hwnd)
        {
            return;
        }

        var foreground = NativeMethods.GetForegroundWindow();
        var currentThread = NativeMethods.GetCurrentThreadId();
        var foregroundThread = foreground != nint.Zero
            ? NativeMethods.GetWindowThreadProcessId(foreground, out _)
            : 0u;

        var attached = false;
        if (foregroundThread != 0 && foregroundThread != currentThread)
        {
            attached = NativeMethods.AttachThreadInput(currentThread, foregroundThread, true);
        }

        try
        {
            NativeMethods.BringWindowToTop(hwnd);
            NativeMethods.SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
            {
                NativeMethods.AttachThreadInput(currentThread, foregroundThread, false);
            }
        }

        if (NativeMethods.GetForegroundWindow() != hwnd)
        {
            NativeMethods.SwitchToThisWindow(hwnd, true);
        }
    }

    public void Dismiss()
    {
        if (!IsVisible)
        {
            return;
        }

        Hide();
        Log.Info("Launchpad dismissed.");
        Dismissed?.Invoke();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _allowClose = true;
        SystemParameters.StaticPropertyChanged -= OnSystemParametersChanged;
        if (IsVisible)
        {
            Hide();
        }

        Close();
        GC.SuppressFinalize(this);
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_allowClose)
        {
            return;
        }

        e.Cancel = true;
        Dismiss();
    }

    private void PositionToWorkArea()
    {
        var workArea = SystemParameters.WorkArea;
        Left = workArea.Left;
        Top = workArea.Top;
        Width = Math.Max(320, workArea.Width);
        Height = Math.Max(240, workArea.Height);
    }

    private void OnSystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!IsOpen)
        {
            return;
        }

        if (!string.IsNullOrEmpty(e.PropertyName)
            && !e.PropertyName.Equals(nameof(SystemParameters.WorkArea), StringComparison.Ordinal))
        {
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (!IsOpen)
            {
                return;
            }

            PositionToWorkArea();
            UpdateLayout();
            RefreshResults(resetSelection: false);
        });
    }

    private void LoadEntries()
    {
        // The catalogue is scanned once at startup (and only rescanned on an explicit "Reload apps").
        // Rebuilding it here on every open used to block the UI thread for ~0.5–1 s per click.
        if (_loadedCatalogVersion == _catalog.Version)
        {
            return;
        }

        _all.Clear();
        foreach (var entry in _catalog.Entries)
        {
            _all.Add(new LaunchpadItem(entry));
        }

        _loadedCatalogVersion = _catalog.Version;
        _warmIndex = 0;
        SchedulePrewarm();
    }

    private void SchedulePrewarm()
    {
        if (_prewarmScheduled || _disposed)
        {
            return;
        }

        _prewarmScheduled = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(PrewarmNextBatch));
    }

    private void PrewarmNextBatch()
    {
        _prewarmScheduled = false;
        if (_disposed)
        {
            return;
        }

        if (_loadedCatalogVersion != _catalog.Version)
        {
            LoadEntries();
        }

        // Extract a few icons per idle slice (about 30–40 ms) so startup stays responsive while
        // the rest of the catalogue warms up in the background.
        const int batch = 4;
        var end = Math.Min(_all.Count, _warmIndex + batch);
        for (; _warmIndex < end; _warmIndex++)
        {
            var entry = _all[_warmIndex].Entry;
            _icons.Resolve(entry.IconPath, entry.IconIndex, entry.TargetPath, entry.Name);
        }

        if (_warmIndex < _all.Count)
        {
            SchedulePrewarm();
        }
    }

    private void ApplyBackdrop(bool soft)
    {
        // A dark scrim: slightly more translucent when the backdrop setting is on, so the desktop
        // ghosts through. (True blur is not available to layered WPF windows without side effects.)
        var center = Color.FromArgb(soft ? (byte)0xF2 : (byte)0xFB, 0x22, 0x25, 0x30);
        var edge = Color.FromArgb(soft ? (byte)0xEF : (byte)0xFB, 0x10, 0x11, 0x16);
        var brush = new RadialGradientBrush(center, edge)
        {
            Center = new Point(0.5, 0.10),
            GradientOrigin = new Point(0.5, 0.10),
            RadiusX = 0.9,
            RadiusY = 0.8,
        };
        brush.Freeze();
        Backdrop.Background = brush;
    }

    private void RefreshResults(bool resetSelection)
    {
        _visible.Clear();
        _visible.AddRange(AppSearch.Rank(_all, i => i.Name, SearchBox.Text, limit: 1000));

        UpdateGridMetrics();

        if (resetSelection || _selected < 0 || _selected >= _visible.Count)
        {
            _selected = _visible.Count > 0 ? 0 : -1;
            _page = 0;
        }
        else
        {
            _page = _grid.PageOf(_selected);
        }

        BuildPage();
    }

    private void UpdateGridMetrics()
    {
        var width = ActualWidth > 0 ? ActualWidth : SystemParameters.WorkArea.Width;
        var height = ActualHeight > 0 ? ActualHeight : SystemParameters.WorkArea.Height;
        _grid = LaunchpadGrid.ForViewport(width, height, _iconSize, _preferredColumns);
        PageHost.Columns = _grid.Columns;
        PageHost.Rows = _grid.Rows;
    }

    private void BuildPage()
    {
        PageHost.Children.Clear();
        _page = _grid.ClampPage(_page, _visible.Count);

        if (_visible.Count == 0)
        {
            EmptyText.Visibility = Visibility.Visible;
            DotsArea.Visibility = Visibility.Collapsed;
            return;
        }

        EmptyText.Visibility = Visibility.Collapsed;

        var first = _grid.FirstIndexOnPage(_page);
        var last = Math.Min(_visible.Count, first + _grid.PageSize);
        for (var i = first; i < last; i++)
        {
            var index = i;
            var item = _visible[i];
            var entry = item.Entry;
            var tile = new LaunchpadTile
            {
                Icon = _icons.Resolve(entry.IconPath, entry.IconIndex, entry.TargetPath, entry.Name),
                Label = item.Name,
                IconSize = _iconSize,
                IsSelected = index == _selected,
            };
            tile.Hovered += (_, _) => SelectIndex(index);
            tile.Activated += (_, _) => Launch(index);
            PageHost.Children.Add(tile);
        }

        BuildDots();
    }

    private void BuildDots()
    {
        DotsHost.Children.Clear();
        var pages = _grid.PageCount(_visible.Count);
        DotsArea.Visibility = pages > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (pages <= 1)
        {
            return;
        }

        for (var p = 0; p < pages; p++)
        {
            var page = p;
            var active = page == _page;
            var pill = new Border
            {
                Height = 6,
                Width = active ? 20 : 6,
                CornerRadius = new CornerRadius(5),
                Background = active ? ActiveDotBrush : InactiveDotBrush,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var hit = new Border
            {
                Background = Brushes.Transparent,
                Padding = new Thickness(4, 8, 4, 8),
                Child = pill,
                Cursor = Cursors.Hand,
            };
            hit.MouseLeftButtonDown += (_, e) =>
            {
                GoToPage(page);
                e.Handled = true;
            };
            DotsHost.Children.Add(hit);
        }
    }

    private void SelectIndex(int index)
    {
        if (index < 0 || index >= _visible.Count || index == _selected)
        {
            return;
        }

        _selected = index;
        var page = _grid.PageOf(index);
        if (page != _page)
        {
            _page = page;
            BuildPage();
        }
        else
        {
            UpdateSelectionVisuals();
        }
    }

    private void UpdateSelectionVisuals()
    {
        var first = _grid.FirstIndexOnPage(_page);
        for (var i = 0; i < PageHost.Children.Count; i++)
        {
            if (PageHost.Children[i] is LaunchpadTile tile)
            {
                tile.SetSelected(first + i == _selected);
            }
        }
    }

    private void MoveSelection(LaunchpadKey key)
    {
        if (_visible.Count == 0)
        {
            return;
        }

        _selected = _grid.Move(_selected, key, _visible.Count);
        _page = _grid.PageOf(_selected);
        BuildPage();
    }

    private void GoToPage(int page)
    {
        if (_visible.Count == 0)
        {
            return;
        }

        var target = _grid.ClampPage(page, _visible.Count);
        if (target == _page)
        {
            return;
        }

        _page = target;
        _selected = _grid.FirstIndexOnPage(_page);
        BuildPage();
    }

    private void Launch(int index)
    {
        if (index < 0 || index >= _visible.Count)
        {
            return;
        }

        var item = _visible[index];
        Dismiss();
        if (ShellLauncher.Launch(item.Entry))
        {
            _tracker.RequestRefresh();
        }
    }

    private void FocusSearch()
    {
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
        SearchBox.CaretIndex = SearchBox.Text.Length;
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        SearchPlaceholder.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (!IsVisible || _all.Count == 0 && _visible.Count == 0)
        {
            return;
        }

        RefreshResults(resetSelection: true);
    }

    private void OnBackdropMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Environment.TickCount64 < _ignoreBackdropUntil)
        {
            e.Handled = true;
            return;
        }

        Dismiss();
        e.Handled = true;
    }

    private void OnPageAreaMouseDown(object sender, MouseButtonEventArgs e)
    {
        // Tiles mark their own mouse-down handled; anything else in the page area is empty space.
        if (Environment.TickCount64 < _ignoreBackdropUntil)
        {
            return;
        }

        Dismiss();
    }

    private void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_visible.Count == 0)
        {
            return;
        }

        GoToPage(_page + (e.Delta > 0 ? -1 : 1));
        e.Handled = true;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Dismiss();
                e.Handled = true;
                break;

            case Key.Enter:
                if (_selected >= 0)
                {
                    Launch(_selected);
                }

                e.Handled = true;
                break;

            case Key.Left:
                MoveSelection(LaunchpadKey.Left);
                e.Handled = true;
                break;

            case Key.Right:
                MoveSelection(LaunchpadKey.Right);
                e.Handled = true;
                break;

            case Key.Up:
                MoveSelection(LaunchpadKey.Up);
                e.Handled = true;
                break;

            case Key.Down:
                MoveSelection(LaunchpadKey.Down);
                e.Handled = true;
                break;

            case Key.Home:
                MoveSelection(LaunchpadKey.Home);
                e.Handled = true;
                break;

            case Key.End:
                MoveSelection(LaunchpadKey.End);
                e.Handled = true;
                break;

            case Key.PageUp:
                MoveSelection(LaunchpadKey.PageUp);
                e.Handled = true;
                break;

            case Key.PageDown:
                MoveSelection(LaunchpadKey.PageDown);
                e.Handled = true;
                break;

            case Key.Tab:
                e.Handled = true;
                break;
        }
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private sealed record LaunchpadItem(AppEntry Entry)
    {
        public string Name => Entry.Name;
    }
}
