using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Harbor.App.Services;

namespace Harbor.App.Controls;

/// <summary>Draws one dock icon (at its current magnified size) plus its running indicator.</summary>
internal sealed class DockItemElement : FrameworkElement
{
    private static readonly Brush DefaultDotActive = Frozen(Color.FromArgb(255, 255, 255, 255));
    private static readonly Brush DefaultDotRunning = Frozen(Color.FromArgb(175, 255, 255, 255));

    private Brush _dotActive = DefaultDotActive;
    private Brush _dotRunning = DefaultDotRunning;
    private bool _pressed;
    private bool _dragging;
    private Point _pressScreenPoint;
    private Point _lastScreenPoint;

    public ImageSource? Icon { get; set; }
    public bool IsRunning { get; set; }
    public bool IsActive { get; set; }

    /// <summary>
    /// Number of open windows in this app's group. The Dock draws one indicator dot per window
    /// (up to three) so an app with several windows is recognisable without hovering.
    /// </summary>
    public int WindowCount { get; set; } = 1;

    /// <summary>App name shown in the macOS-style tooltip bubble above the icon.</summary>
    public string Label { get; set; } = "";

    public event EventHandler? Clicked;

    /// <summary>A press moved far enough to become a Dock drag; the point is in screen pixels.</summary>
    public event Action<DockItemElement, Point>? DragStarted;

    /// <summary>The pointer moved while dragging this icon; the point is in screen pixels.</summary>
    public event Action<DockItemElement, Point>? DragMoved;

    /// <summary>The drag ended (or was cancelled); the point is in screen pixels.</summary>
    public event Action<DockItemElement, Point, bool>? DragCompleted;

    /// <summary>Running indicator colours follow the bar/Dock palette (dark ink on a light Dock).</summary>
    public void ApplyTheme(ThemePalette palette)
    {
        _dotActive = palette.DockDotActive;
        _dotRunning = palette.DockDotRunning;
        InvalidateVisual();
    }

    public DockItemElement()
    {
        Cursor = Cursors.Arrow;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    public void UpdateState(ImageSource? icon, bool running, bool active, int windowCount = 1)
    {
        Icon = icon;
        IsRunning = running;
        IsActive = active;
        WindowCount = Math.Max(1, windowCount);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        // Transparent fill so the whole scaled square (and the dot strip) is hit-testable.
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));

        var dotZone = Math.Max(0, ActualHeight - ActualWidth);
        var size = Math.Min(ActualWidth, Math.Max(0, ActualHeight - dotZone));
        if (Icon is not null && size > 0)
        {
            if (_pressed)
            {
                var pressedSize = size * 0.92;
                var inset = (size - pressedSize) / 2.0;
                drawingContext.DrawImage(Icon, new Rect(inset, inset, pressedSize, pressedSize));
            }
            else
            {
                drawingContext.DrawImage(Icon, new Rect(0, 0, size, size));
            }
        }

        if (IsRunning)
        {
            var radius = 2.2;
            var dots = Math.Clamp(WindowCount, 1, 3);
            var spacing = dots > 1 ? 6.4 : 0.0;
            var center = new Point(ActualWidth / 2.0, ActualHeight - (dotZone / 2.0));
            var brush = IsActive ? _dotActive : _dotRunning;
            for (var i = 0; i < dots; i++)
            {
                var x = center.X + (i - ((dots - 1) / 2.0)) * spacing;
                drawingContext.DrawEllipse(brush, null, new Point(x, center.Y), radius, radius);
            }
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        var wasDragging = _dragging;
        var wasPressed = _pressed;
        _dragging = false;
        _pressed = false;
        _lastScreenPoint = PointToScreen(e.GetPosition(this));
        InvalidateVisual();

        // Capture keeps the release on the icon that received the press even while the dock is
        // re-arranging itself for magnification. Release outside the icon cancels the click.
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        if (wasDragging)
        {
            DragCompleted?.Invoke(this, _lastScreenPoint, false);
            e.Handled = true;
            return;
        }

        var position = e.GetPosition(this);
        if (wasPressed && new Rect(0, 0, ActualWidth, ActualHeight).Contains(position))
        {
            Clicked?.Invoke(this, EventArgs.Empty);
        }

        e.Handled = true;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (CaptureMouse())
        {
            _pressed = true;
            _dragging = false;
            _pressScreenPoint = PointToScreen(e.GetPosition(this));
            _lastScreenPoint = _pressScreenPoint;
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_pressed && !_dragging)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var screenPoint = PointToScreen(e.GetPosition(this));
        _lastScreenPoint = screenPoint;
        if (!_dragging)
        {
            if (Math.Abs(screenPoint.X - _pressScreenPoint.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(screenPoint.Y - _pressScreenPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            _pressed = false;
            _dragging = true;
            InvalidateVisual();
            DragStarted?.Invoke(this, screenPoint);
        }
        else
        {
            DragMoved?.Invoke(this, screenPoint);
        }

        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        var wasDragging = _dragging;
        _pressed = false;
        _dragging = false;
        InvalidateVisual();
        if (wasDragging)
        {
            DragCompleted?.Invoke(this, _lastScreenPoint, true);
        }
    }

    /// <summary>Cancels an in-progress drag without raising a completion event.</summary>
    public void CancelDrag()
    {
        _pressed = false;
        _dragging = false;
        InvalidateVisual();
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
