using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Harbor.App.Interop;
using Harbor.Core;

namespace Harbor.App.MenuBar;

/// <summary>
/// macOS-style traffic lights drawn over the caption of the foreground window when that window
/// has a genuine native title bar. The overlay is a tiny layered, no-activate, topmost window:
/// hovering reveals the close / minimize / zoom glyphs and clicking posts WM_SYSCOMMAND to the
/// target window, so the buttons behave like the native caption buttons without ever taking
/// focus. It hides itself for custom-title-bar apps, maximized windows tucked under the menu
/// bar, elevated targets (UIPI would drop the command), Harbor's own surfaces and while a bar
/// menu or panel is open.
/// </summary>
public sealed class TrafficLightsWindow : Window, IDisposable
{
    private const double LightSize = 12;
    private const double LightGap = 8;
    private const double GroupWidth = (LightSize * 3) + (LightGap * 2);
    private const double LeftInset = 9;
    private const double BarHeightDip = 30;
    private const int PollMilliseconds = 50;

    // Windows hit-tests layered windows per pixel and lets the mouse through where alpha is zero.
    // A nearly invisible carrier over the whole group keeps hover steady across the gaps.
    private static readonly Brush HitCarrier = Frozen(0x01, 0x00, 0x00, 0x00);
    private static readonly Brush GlyphBrush = Frozen(0xB8, 0x00, 0x00, 0x00);
    private static readonly Brush CloseFill = Frozen(0xFF, 0xFF, 0x5F, 0x57);
    private static readonly Brush CloseStroke = Frozen(0xFF, 0xE0, 0x44, 0x3E);
    private static readonly Brush MinimizeFill = Frozen(0xFF, 0xFE, 0xBC, 0x2E);
    private static readonly Brush MinimizeStroke = Frozen(0xFF, 0xD8, 0x9E, 0x24);
    private static readonly Brush ZoomFill = Frozen(0xFF, 0x28, 0xC8, 0x40);
    private static readonly Brush ZoomStroke = Frozen(0xFF, 0x1D, 0xA8, 0x2C);

    private readonly Func<bool> _isSuppressed;
    private readonly Func<int>? _barBottomPixels;
    private readonly DispatcherTimer _timer;
    private readonly Light _close;
    private readonly Light _minimize;
    private readonly Light _zoom;
    private readonly uint _ownProcessId = (uint)Environment.ProcessId;
    private readonly bool _selfElevated;
    private nint _hwnd;
    private nint _target;
    private uint _targetProcessId;
    private bool _targetElevated;
    private bool _targetChecked;
    private string _zoomTip = "Zoom";
    private double _scale = 1;
    private bool _hovered;
    private bool _enabled;
    private bool _disposed;

    public TrafficLightsWindow(Func<bool> isSuppressed, bool enabled = true, Func<int>? barBottomPixels = null)
    {
        _isSuppressed = isSuppressed ?? throw new ArgumentNullException(nameof(isSuppressed));
        _barBottomPixels = barBottomPixels;
        _enabled = enabled;
        _selfElevated = NativeMethods.IsProcessElevated(_ownProcessId);

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.Manual;
        Focusable = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Title = "Harbor Traffic Lights";
        Width = GroupWidth;
        Height = LightSize;

        _close = CreateLight("Close", CloseFill, CloseStroke, GlyphKind.Cross, OnClose);
        _minimize = CreateLight("Minimize", MinimizeFill, MinimizeStroke, GlyphKind.Bar, OnMinimize);
        _zoom = CreateLight("Zoom", ZoomFill, ZoomStroke, GlyphKind.Zoom, OnZoom);

        var root = new Grid
        {
            Width = GroupWidth,
            Height = LightSize,
            Background = HitCarrier,
        };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LightSize) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LightGap) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LightSize) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LightGap) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LightSize) });
        Grid.SetColumn(_close.Root, 0);
        Grid.SetColumn(_minimize.Root, 2);
        Grid.SetColumn(_zoom.Root, 4);
        root.Children.Add(_close.Root);
        root.Children.Add(_minimize.Root);
        root.Children.Add(_zoom.Root);
        root.MouseEnter += (_, _) => SetHovered(true);
        root.MouseLeave += (_, _) => SetHovered(false);
        Content = root;

        SourceInitialized += OnSourceInitialized;
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(PollMilliseconds),
        };
        _timer.Tick += (_, _) => UpdateOverlay();

        // Create the window handle up front so the first poll already knows the monitor scale;
        // the window itself stays hidden until a foreground window qualifies.
        new WindowInteropHelper(this).EnsureHandle();
        if (_enabled)
        {
            _timer.Start();
            UpdateOverlay();
        }
    }

    /// <summary>Turn the overlay on or off (the tray toggle).</summary>
    public void SetEnabled(bool enabled)
    {
        if (_disposed || _enabled == enabled)
        {
            return;
        }

        _enabled = enabled;
        if (enabled)
        {
            _timer.Start();
            UpdateOverlay();
        }
        else
        {
            _timer.Stop();
            HideOverlay();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        try
        {
            Close();
        }
        catch (Exception)
        {
        }

        GC.SuppressFinalize(this);
    }

    private static Brush Frozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private enum GlyphKind
    {
        Cross,
        Bar,
        Zoom,
    }

    private static Light CreateLight(string tooltip, Brush fill, Brush stroke, GlyphKind glyphKind, MouseButtonEventHandler onClick)
    {
        var root = new Grid
        {
            Width = LightSize,
            Height = LightSize,
            Background = Brushes.Transparent,
        };
        ToolTipService.SetInitialShowDelay(root, 700);
        ToolTipService.SetShowDuration(root, 4000);
        ToolTipService.SetToolTip(root, tooltip);

        root.Children.Add(new Ellipse
        {
            Fill = fill,
            Stroke = stroke,
            StrokeThickness = 0.8,
            Width = LightSize,
            Height = LightSize,
            IsHitTestVisible = false,
        });

        Shape glyph;
        switch (glyphKind)
        {
            case GlyphKind.Cross:
                glyph = new Path
                {
                    Data = Geometry.Parse("M 0,0 L 7,7 M 7,0 L 0,7"),
                    Stroke = GlyphBrush,
                    StrokeThickness = 1.5,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                };
                break;
            case GlyphKind.Bar:
                glyph = new Rectangle
                {
                    Width = 7,
                    Height = 1.9,
                    RadiusX = 0.95,
                    RadiusY = 0.95,
                    Fill = GlyphBrush,
                };
                break;
            default:
                glyph = new Path
                {
                    // Two opposed corner triangles, like the macOS full-screen glyph.
                    Data = Geometry.Parse("M 2.2,0 L 8,0 L 8,5.8 Z M 5.8,8 L 0,8 L 0,2.2 Z"),
                    Fill = GlyphBrush,
                    Width = 7.2,
                    Height = 7.2,
                    Stretch = Stretch.Uniform,
                };
                break;
        }

        glyph.HorizontalAlignment = HorizontalAlignment.Center;
        glyph.VerticalAlignment = VerticalAlignment.Center;
        glyph.Opacity = 0;
        glyph.IsHitTestVisible = false;
        root.Children.Add(glyph);
        root.MouseLeftButtonUp += onClick;
        return new Light(root, glyph);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        if (_hwnd == nint.Zero)
        {
            return;
        }

        var exStyle = NativeMethods.GetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeMethods.WS_EX_TOOLWINDOW | NativeMethods.WS_EX_NOACTIVATE;
        NativeMethods.SetWindowLongPtr(_hwnd, NativeMethods.GWL_EXSTYLE, (nint)exStyle);
        UpdateMetrics();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (!_disposed)
        {
            UpdateMetrics();
        }
    }

    private void UpdateMetrics()
    {
        var dpi = _hwnd != nint.Zero ? NativeMethods.GetDpiForWindow(_hwnd) : 0;
        _scale = dpi > 0 ? dpi / 96.0 : 1.0;
    }

    /// <summary>
    /// Bottom edge of Harbor's bar in physical pixels. The bar owns the top AppBar band, so this
    /// is the band's bottom (a maximized window starts exactly there and still qualifies). Without
    /// a provider the legacy work-area-relative estimate is used.
    /// </summary>
    private int BarBottomPx()
    {
        if (_barBottomPixels is not null)
        {
            return _barBottomPixels();
        }

        return (int)Math.Ceiling((SystemParameters.WorkArea.Top + BarHeightDip) * _scale);
    }

    private void UpdateOverlay()
    {
        if (_disposed)
        {
            return;
        }

        if (!_enabled || _isSuppressed())
        {
            HideOverlay();
            return;
        }

        var foreground = NativeMethods.GetForegroundWindow();
        if (foreground == nint.Zero || foreground == _hwnd)
        {
            HideOverlay();
            return;
        }

        NativeMethods.GetWindowThreadProcessId(foreground, out var processId);
        if (processId == _ownProcessId
            || !NativeMethods.IsWindowVisible(foreground)
            || NativeMethods.IsIconic(foreground)
            || NativeMethods.IsCloaked(foreground))
        {
            HideOverlay();
            return;
        }

        var style = NativeMethods.GetWindowLongPtr(foreground, NativeMethods.GWL_STYLE).ToInt64();
        var exStyle = NativeMethods.GetWindowLongPtr(foreground, NativeMethods.GWL_EXSTYLE).ToInt64();
        if ((style & NativeMethods.WS_CAPTION) != NativeMethods.WS_CAPTION
            || (exStyle & TrafficLightPolicy.WsExToolWindow) != 0
            || !NativeMethods.TryGetExtendedFrameBounds(foreground, out var frame)
            || !NativeMethods.TryGetClientOrigin(foreground, out var clientOrigin))
        {
            HideOverlay();
            return;
        }

        // Native windows put the client area below the caption; apps with custom title bars draw
        // their chrome inside the client area, so the measured caption height is about zero.
        var captionPx = clientOrigin.Y - frame.Top;
        if (!TrafficLightPolicy.HasNativeCaption(style, exStyle, captionPx / _scale)
            || !TrafficLightPolicy.IsBelowBar(frame.Top, BarBottomPx()))
        {
            HideOverlay();
            return;
        }

        var primary = NativeMethods.GetPrimaryMonitorBounds();
        if (frame.Left < primary.Left || frame.Left + 120 > primary.Right || frame.Top < primary.Top)
        {
            HideOverlay();
            return;
        }

        // Elevated targets cannot receive WM_SYSCOMMAND from a standard-privilege Harbor (UIPI).
        if (!_selfElevated)
        {
            if (foreground != _target || processId != _targetProcessId || !_targetChecked)
            {
                _targetProcessId = processId;
                _targetElevated = NativeMethods.IsProcessElevated(processId);
                _targetChecked = true;
            }

            if (_targetElevated)
            {
                HideOverlay();
                return;
            }
        }

        _target = foreground;

        var lightPx = LightSize * _scale;
        var left = Math.Round((frame.Left + (LeftInset * _scale)) / _scale);
        var top = Math.Round((frame.Top + ((captionPx - lightPx) / 2.0)) / _scale);
        if (Math.Abs(Left - left) > 0.01 || Math.Abs(Top - top) > 0.01)
        {
            Left = left;
            Top = top;
        }

        _close.SetAvailable(true);
        _minimize.SetAvailable(TrafficLightPolicy.CanMinimize(style));
        _zoom.SetAvailable(TrafficLightPolicy.CanZoom(style));
        var zoomTip = NativeMethods.IsZoomed(foreground) ? "Restore" : "Zoom";
        if (_zoomTip != zoomTip)
        {
            _zoomTip = zoomTip;
            ToolTipService.SetToolTip(_zoom.Root, zoomTip);
        }

        if (!IsVisible)
        {
            Show();
        }
    }

    private void HideOverlay()
    {
        if (_hovered)
        {
            SetHovered(false);
        }

        if (IsVisible)
        {
            Hide();
        }

        _target = nint.Zero;
        _targetChecked = false;
    }

    private void SetHovered(bool hovered)
    {
        if (_hovered == hovered)
        {
            return;
        }

        _hovered = hovered;
        var opacity = hovered ? 1 : 0;
        _close.Glyph.Opacity = opacity;
        _minimize.Glyph.Opacity = opacity;
        _zoom.Glyph.Opacity = opacity;
    }

    private void OnClose(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        SendCommand(NativeMethods.SC_CLOSE);
        HideOverlay();
    }

    private void OnMinimize(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        SendCommand(NativeMethods.SC_MINIMIZE);
        HideOverlay();
    }

    private void OnZoom(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        var target = _target;
        if (target == nint.Zero || !NativeMethods.IsWindow(target))
        {
            return;
        }

        SendCommand(NativeMethods.IsZoomed(target) ? NativeMethods.SC_RESTORE : NativeMethods.SC_MAXIMIZE);
    }

    private void SendCommand(int command)
    {
        var target = _target;
        if (target != nint.Zero && NativeMethods.IsWindow(target))
        {
            NativeMethods.PostMessage(target, NativeMethods.WM_SYSCOMMAND, (nint)command, nint.Zero);
        }
    }

    private sealed class Light
    {
        public Light(Grid root, Shape glyph)
        {
            Root = root;
            Glyph = glyph;
        }

        public Grid Root { get; }
        public Shape Glyph { get; }
        public bool Available { get; private set; } = true;

        public void SetAvailable(bool available)
        {
            if (Available == available)
            {
                return;
            }

            Available = available;
            Root.Opacity = available ? 1 : 0.35;
            Root.IsHitTestVisible = available;
        }
    }
}
