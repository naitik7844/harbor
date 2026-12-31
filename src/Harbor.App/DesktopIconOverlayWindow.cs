using System.IO;
using System.Text;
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
/// Renders the desktop icons as macOS-inspired rounded tiles. The layer is owned by Explorer's
/// desktop window (so normal windows stay above it), mirrors the live icon names and grid cells
/// from <see cref="DesktopIconService"/>, and delegates launches and drag moves back to the shell.
/// Explorer's own icon listview is hidden only while this window is active and restored on exit.
/// </summary>
public sealed class DesktopIconOverlayWindow : Window, IDisposable
{
    private readonly DesktopIconService _service;
    private readonly DesktopIconResolver _visuals;
    private readonly Canvas _canvas;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<string, DesktopIconTile> _tiles = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _selectedIds = new(StringComparer.OrdinalIgnoreCase);

    private DesktopIconViewSnapshot? _snapshot;
    private Matrix _toDevice = Matrix.Identity;
    private Matrix _fromDevice = Matrix.Identity;
    private string _signature = "";
    private bool _refreshing;
    private bool _refreshQueued;
    private bool _loaded;
    private bool _disposed;

    private DesktopIconTile? _pressTile;
    private DesktopIconTile? _dragTile;
    private Point _pressStart;
    private Point _pressOrigin;
    private bool _dragging;
    private bool _collapseSelectionOnClick;

    public DesktopIconOverlayWindow(DesktopIconService service)
    {
        _service = service;
        _visuals = new DesktopIconResolver(new IconService());
        Title = "Harbor Desktop";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Focusable = false;
        Topmost = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;

        _canvas = new Canvas
        {
            Background = Brushes.Transparent,
            ClipToBounds = true,
        };
        _canvas.MouseLeftButtonDown += OnCanvasMouseLeftButtonDown;
        Content = _canvas;

        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(2200),
        };
        _timer.Tick += (_, _) =>
        {
            EnsureDesktopIntegration();
            RequestRefresh();
        };

        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            DesktopOverlayNative.AttachToDesktop(hwnd);
        };
        Loaded += (_, _) =>
        {
            _loaded = true;
            UpdateBoundsAndTransform();
            EnsureDesktopIntegration();
            Log.Info($"Desktop icon layer loaded ({ActualWidth:0}x{ActualHeight:0} window, {_canvas.ActualWidth:0}x{_canvas.ActualHeight:0} canvas).");
            RequestRefresh();
            _timer.Start();
        };
        Closed += (_, _) => Cleanup();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    /// <summary>Ask for a fresh snapshot of Explorer's desktop items and positions.</summary>
    public void RequestRefresh()
    {
        if (_disposed || !_loaded || _dragging)
        {
            return;
        }

        if (_refreshing)
        {
            _refreshQueued = true;
            return;
        }

        _refreshing = true;
        var thread = new Thread(() =>
        {
            DesktopIconViewSnapshot? snapshot = null;
            try
            {
                snapshot = _service.ReadSnapshot();
            }
            catch (Exception ex)
            {
                Log.Warn("Could not refresh desktop icons", ex);
            }

            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                _refreshing = false;
                if (_disposed)
                {
                    return;
                }

                if (snapshot is not null)
                {
                    ApplySnapshot(snapshot);
                }

                if (_refreshQueued)
                {
                    _refreshQueued = false;
                    RequestRefresh();
                }
            }));
        })
        {
            IsBackground = true,
            Name = "Harbor desktop icons",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>Last-chance restore used during shutdown if the WPF exit path is shortened.</summary>
    public static void RestoreNativeDesktopIcons()
    {
        try
        {
            DesktopOverlayNative.RestoreNativeIcons();
        }
        catch (Exception)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        Cleanup();
        try
        {
            Close();
        }
        catch (Exception)
        {
        }
    }

    private void Cleanup()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        DesktopOverlayNative.RestoreNativeIcons();
        Log.Info("Desktop icon layer closed; native desktop icons restored.");
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (_disposed)
            {
                return;
            }

            UpdateBoundsAndTransform();
            RequestRefresh();
        }));
    }

    private void UpdateBoundsAndTransform()
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is null)
        {
            return;
        }

        var fromDevice = source.CompositionTarget.TransformFromDevice;
        _fromDevice = fromDevice;
        _toDevice = fromDevice;
        if (_toDevice.HasInverse)
        {
            _toDevice.Invert();
        }
        var bounds = NativeMethods.GetPrimaryMonitorBounds();
        var topLeft = fromDevice.Transform(new Point(bounds.Left, bounds.Top));
        var bottomRight = fromDevice.Transform(new Point(bounds.Right, bounds.Bottom));
        var width = Math.Max(1, bottomRight.X - topLeft.X);
        var height = Math.Max(1, bottomRight.Y - topLeft.Y);
        if (Math.Abs(Left - topLeft.X) > 0.5 || Math.Abs(Top - topLeft.Y) > 0.5)
        {
            Left = topLeft.X;
            Top = topLeft.Y;
        }

        if (Math.Abs(Width - width) > 0.5)
        {
            Width = width;
        }

        if (Math.Abs(Height - height) > 0.5)
        {
            Height = height;
        }
    }

    private void EnsureDesktopIntegration()
    {
        if (_disposed)
        {
            return;
        }

        DesktopOverlayNative.HideNativeIcons();
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != nint.Zero)
        {
            DesktopOverlayNative.AttachToDesktop(hwnd);
        }
    }

    private void ApplySnapshot(DesktopIconViewSnapshot snapshot)
    {
        if (_disposed || _dragging)
        {
            return;
        }

        UpdateTransformOnly();
        _snapshot = snapshot;

        var signature = BuildSignature(snapshot);
        if (signature == _signature)
        {
            return;
        }

        _signature = signature;
        Log.Info($"Desktop icon layer drawing {snapshot.Items.Count} icons on a {snapshot.SpacingX}x{snapshot.SpacingY} grid.");
        var liveIds = new HashSet<string>(snapshot.Items.Select(i => i.Id), StringComparer.OrdinalIgnoreCase);

        foreach (var staleId in _tiles.Keys.Where(id => !liveIds.Contains(id)).ToList())
        {
            _canvas.Children.Remove(_tiles[staleId]);
            _tiles.Remove(staleId);
        }

        _selectedIds.RemoveWhere(id => !liveIds.Contains(id));

        var cellWidth = Math.Max(1, Math.Abs(_fromDevice.Transform(new Point(snapshot.SpacingX, 0)).X - _fromDevice.Transform(new Point(0, 0)).X));
        var cellHeight = Math.Max(1, Math.Abs(_fromDevice.Transform(new Point(0, snapshot.SpacingY)).Y - _fromDevice.Transform(new Point(0, 0)).Y));

        foreach (var item in snapshot.Items)
        {
            if (string.IsNullOrWhiteSpace(item.Id))
            {
                continue;
            }

            if (!_tiles.TryGetValue(item.Id, out var tile))
            {
                tile = new DesktopIconTile();
                tile.Pressed += OnTilePressed;
                tile.Moved += OnTileMoved;
                tile.Released += OnTileReleased;
                _tiles[item.Id] = tile;
                _canvas.Children.Add(tile);
            }

            var visual = _visuals.Resolve(item.Id, item.Name);
            tile.Configure(item.Id, item.Name, visual, cellWidth, cellHeight);
            tile.SetSelected(_selectedIds.Contains(item.Id));

            var cell = _fromDevice.Transform(new Point(item.X, item.Y));
            Canvas.SetLeft(tile, cell.X);
            Canvas.SetTop(tile, cell.Y);
            Panel.SetZIndex(tile, 0);
            if (!ReferenceEquals(tile, _dragTile))
            {
                Panel.SetZIndex(tile, 0);
                tile.Opacity = 1;
            }
        }

        UpdateLayout();
        if (_visuals.Failures.Count > 0)
        {
            Log.Warn($"Desktop icon fallback used for: {string.Join(", ", _visuals.Failures.Distinct(StringComparer.OrdinalIgnoreCase))}");
        }
        else
        {
            Log.Info($"Desktop icon layer prepared {snapshot.Items.Count} icons with no fallbacks.");
        }
    }

    private void UpdateTransformOnly()
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is null)
        {
            return;
        }

        _fromDevice = source.CompositionTarget.TransformFromDevice;
        _toDevice = _fromDevice;
        if (_toDevice.HasInverse)
        {
            _toDevice.Invert();
        }
    }

    private static string BuildSignature(DesktopIconViewSnapshot snapshot)
    {
        var builder = new StringBuilder();
        builder.Append(snapshot.SpacingX).Append('x').Append(snapshot.SpacingY)
            .Append('@').Append(snapshot.AnchorX).Append(',').Append(snapshot.AnchorY)
            .Append('|').Append(snapshot.WorkArea.Left).Append(',').Append(snapshot.WorkArea.Top)
            .Append(',').Append(snapshot.WorkArea.Right).Append(',').Append(snapshot.WorkArea.Bottom);
        foreach (var item in snapshot.Items)
        {
            builder.Append('\n')
                .Append(item.Id).Append('\t')
                .Append(item.Name).Append('\t')
                .Append(item.X).Append(',').Append(item.Y);
        }

        return builder.ToString();
    }

    private void OnCanvasMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource == _canvas)
        {
            ClearSelection();
            e.Handled = true;
        }
    }

    private void OnTilePressed(DesktopIconTile tile, MouseButtonEventArgs e)
    {
        if (e.ClickCount >= 2)
        {
            if (!_selectedIds.Contains(tile.ItemId))
            {
                SelectSingle(tile);
            }

            Launch(tile);
            e.Handled = true;
            return;
        }

        var control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        _collapseSelectionOnClick = false;
        if (control)
        {
            if (!_selectedIds.Add(tile.ItemId))
            {
                _selectedIds.Remove(tile.ItemId);
            }

            tile.SetSelected(_selectedIds.Contains(tile.ItemId));
        }
        else if (!_selectedIds.Contains(tile.ItemId))
        {
            SelectSingle(tile);
        }
        else if (_selectedIds.Count > 1)
        {
            _collapseSelectionOnClick = true;
        }

        _pressTile = tile;
        _dragging = false;
        _pressStart = e.GetPosition(_canvas);
        _pressOrigin = new Point(Canvas.GetLeft(tile), Canvas.GetTop(tile));
        if (tile.CaptureMouse())
        {
            e.Handled = true;
        }
    }

    private void OnTileMoved(DesktopIconTile tile, MouseEventArgs e)
    {
        if (!ReferenceEquals(_pressTile, tile) || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var position = e.GetPosition(_canvas);
        var dx = position.X - _pressStart.X;
        var dy = position.Y - _pressStart.Y;
        if (!_dragging && ((dx * dx) + (dy * dy) > 25))
        {
            _dragging = true;
            _dragTile = tile;
            Panel.SetZIndex(tile, 500);
            tile.Opacity = 0.86;
        }

        if (_dragging)
        {
            Canvas.SetLeft(tile, _pressOrigin.X + dx);
            Canvas.SetTop(tile, _pressOrigin.Y + dy);
            e.Handled = true;
        }
    }

    private void OnTileReleased(DesktopIconTile tile, MouseButtonEventArgs e)
    {
        if (!ReferenceEquals(_pressTile, tile))
        {
            return;
        }

        var wasDragging = _dragging;
        tile.ReleaseMouseCapture();
        _pressTile = null;
        _dragTile = null;
        _dragging = false;
        e.Handled = true;

        if (wasDragging)
        {
            tile.Opacity = 1;
            Panel.SetZIndex(tile, 0);
            CommitDrag(tile);
        }
        else if (_collapseSelectionOnClick)
        {
            _collapseSelectionOnClick = false;
            SelectSingle(tile);
        }
        else
        {
            _collapseSelectionOnClick = false;
        }
    }

    private void CommitDrag(DesktopIconTile tile)
    {
        var snapshot = _snapshot;
        if (snapshot is null)
        {
            RequestRefresh();
            return;
        }

        var dropped = _toDevice.Transform(new Point(Canvas.GetLeft(tile), Canvas.GetTop(tile)));
        var cell = DesktopIconLayout.SnapToCell(
            snapshot.WorkArea,
            snapshot.AnchorX,
            snapshot.AnchorY,
            snapshot.SpacingX,
            snapshot.SpacingY,
            (int)Math.Round(dropped.X),
            (int)Math.Round(dropped.Y));

        var snapped = _fromDevice.Transform(new Point(cell.X, cell.Y));
        Canvas.SetLeft(tile, snapped.X);
        Canvas.SetTop(tile, snapped.Y);

        var current = snapshot.Items.FirstOrDefault(i => i.Id.Equals(tile.ItemId, StringComparison.OrdinalIgnoreCase));
        if (current is not null && current.X == cell.X && current.Y == cell.Y)
        {
            return;
        }

        var id = tile.ItemId;
        var x = cell.X;
        var y = cell.Y;
        var thread = new Thread(() =>
        {
            var moved = false;
            try
            {
                moved = _service.MoveIcon(id, x, y);
            }
            catch (Exception ex)
            {
                Log.Warn("Could not move desktop icon", ex);
            }

            if (!moved)
            {
                Log.Warn($"Desktop icon move was not applied for '{id}'.");
            }

            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(RequestRefresh));
        })
        {
            IsBackground = true,
            Name = "Harbor desktop icon move",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private void Launch(DesktopIconTile tile)
    {
        var id = tile.ItemId;
        Log.Info($"Desktop icon opened: {tile.ItemName} ({id})");
        if (id.StartsWith("::", StringComparison.Ordinal))
        {
            ShellLauncher.Launch(ShellLauncher.WindowsTool("explorer.exe"), id, null);
            return;
        }

        var isFile = File.Exists(id);
        var workingDirectory = isFile ? Path.GetDirectoryName(id) : null;
        ShellLauncher.Launch(id, null, workingDirectory);
    }

    private void SelectSingle(DesktopIconTile tile)
    {
        _selectedIds.Clear();
        _selectedIds.Add(tile.ItemId);
        UpdateSelectionVisuals();
    }

    private void ClearSelection()
    {
        if (_selectedIds.Count == 0)
        {
            return;
        }

        _selectedIds.Clear();
        UpdateSelectionVisuals();
    }

    private void UpdateSelectionVisuals()
    {
        foreach (var (id, tile) in _tiles)
        {
            tile.SetSelected(_selectedIds.Contains(id));
        }
    }
}
