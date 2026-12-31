using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Harbor.App.Services;

namespace Harbor.App.Controls;

internal enum DockIndicatorSide
{
    Bottom,
    Left,
    Right,
}

/// <summary>Draws one dock icon (at its current magnified size) plus its running indicator.</summary>
internal sealed class DockItemElement : FrameworkElement
{
    private static readonly Brush DefaultDotActive = Frozen(Color.FromArgb(255, 255, 255, 255));
    private static readonly Brush DefaultDotRunning = Frozen(Color.FromArgb(175, 255, 255, 255));
    private static readonly Brush BadgeRed = Frozen(Color.FromRgb(0xFF, 0x3B, 0x30));
    private static readonly Brush BadgeText = Brushes.White;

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

    /// <summary>Unread count parsed from window titles ("(3) WhatsApp"), already formatted as "99+".</summary>
    public string? Badge { get; set; }

    /// <summary>A minimized window tile draws a small window glyph in the icon's corner.</summary>
    public bool IsWindowItem { get; set; }

    /// <summary>Dragged far enough out of the Dock to be unpinned on release: dim the tile and show a remove mark.</summary>
    public bool IsRemoving { get; set; }

    /// <summary>Whether running indicators are enabled in the Dock settings.</summary>
    public bool ShowDots { get; set; } = true;

    /// <summary>Where the running dots sit relative to the icon (bottom for a horizontal Dock, side for a side Dock).</summary>
    public DockIndicatorSide IndicatorSide { get; set; } = DockIndicatorSide.Bottom;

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

    public void UpdateState(
        ImageSource? icon,
        bool running,
        bool active,
        int windowCount = 1,
        string? badge = null,
        bool isWindowItem = false)
    {
        Icon = icon;
        IsRunning = running;
        IsActive = active;
        WindowCount = Math.Max(1, windowCount);
        Badge = badge;
        IsWindowItem = isWindowItem;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        // Transparent fill so the whole scaled rectangle (and the dot strip) is hit-testable.
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));

        var side = IndicatorSide;
        var dotZone = side == DockIndicatorSide.Bottom
            ? Math.Max(0, ActualHeight - ActualWidth)
            : Math.Max(0, ActualWidth - ActualHeight);
        var size = side == DockIndicatorSide.Bottom
            ? Math.Min(ActualWidth, Math.Max(0, ActualHeight - dotZone))
            : Math.Min(ActualHeight, Math.Max(0, ActualWidth - dotZone));
        double iconX = side == DockIndicatorSide.Left ? dotZone : 0;
        double iconY = 0;

        if (Icon is not null && size > 0)
        {
            var rect = _pressed
                ? new Rect(
                    iconX + ((size - (size * 0.92)) / 2.0),
                    iconY + ((size - (size * 0.92)) / 2.0),
                    size * 0.92,
                    size * 0.92)
                : new Rect(iconX, iconY, size, size);
            drawingContext.DrawImage(Icon, rect);
        }

        if (IsRunning && ShowDots)
        {
            var radius = 2.2;
            var dots = Math.Clamp(WindowCount, 1, 3);
            var spacing = dots > 1 ? 6.4 : 0.0;
            var vertical = side != DockIndicatorSide.Bottom;
            var centerX = side switch
            {
                DockIndicatorSide.Left => dotZone / 2.0,
                DockIndicatorSide.Right => ActualWidth - (dotZone / 2.0),
                _ => ActualWidth / 2.0,
            };
            var centerY = side == DockIndicatorSide.Bottom
                ? ActualHeight - (dotZone / 2.0)
                : ActualHeight / 2.0;
            var brush = IsActive ? _dotActive : _dotRunning;
            for (var i = 0; i < dots; i++)
            {
                var offset = (i - ((dots - 1) / 2.0)) * spacing;
                var point = vertical
                    ? new Point(centerX, centerY + offset)
                    : new Point(centerX + offset, centerY);
                drawingContext.DrawEllipse(brush, null, point, radius, radius);
            }
        }

        if (IsRemoving && size > 0)
        {
            var scrim = Frozen(Color.FromArgb(150, 16, 18, 22));
            drawingContext.DrawRoundedRectangle(
                scrim,
                null,
                new Rect(iconX, iconY, size, size),
                size * 0.22,
                size * 0.22);
            var radius = Math.Max(6.0, size * 0.2);
            var center = new Point(iconX + size / 2.0, iconY + size / 2.0);
            drawingContext.DrawEllipse(BadgeRed, null, center, radius, radius);
            var minusPen = new Pen(BadgeText, Math.Max(1.6, radius * 0.28))
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
            };
            minusPen.Freeze();
            drawingContext.DrawLine(
                minusPen,
                new Point(center.X - (radius * 0.48), center.Y),
                new Point(center.X + (radius * 0.48), center.Y));
        }

        if (IsWindowItem && size > 0)
        {
            // Small "window" mark in the bottom-right corner of a minimized-window tile.
            var d = size * 0.38;
            var rect = new Rect(iconX + size - d, iconY + size - (d * 0.85), d, d * 0.8);
            var fill = new SolidColorBrush(Color.FromArgb(235, 40, 42, 48));
            fill.Freeze();
            var pen = new Pen(_dotActive, 1);
            pen.Freeze();
            drawingContext.DrawRoundedRectangle(fill, pen, rect, 3, 3);
            drawingContext.DrawLine(pen,
                new Point(rect.Left + 2, rect.Top + (rect.Height * 0.32)),
                new Point(rect.Right - 2, rect.Top + (rect.Height * 0.32)));
        }

        if (!string.IsNullOrEmpty(Badge) && size > 0)
        {
            var fontSize = Math.Max(9.0, size * 0.235);
            var text = new FormattedText(
                Badge,
                CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(
                    new FontFamily("Segoe UI Variable Display, Segoe UI"),
                    FontStyles.Normal,
                    FontWeights.Bold,
                    FontStretches.Normal),
                fontSize,
                BadgeText,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            var height = Math.Max(13.0, size * 0.36);
            var width = Math.Max(height, text.Width + (height * 0.58));
            var right = Math.Min(ActualWidth, iconX + size);
            var left = Math.Max(0, right - width);
            var top = Math.Max(0, iconY - (height * 0.08));
            if (iconY <= 0)
            {
                top = 1;
            }

            var bubble = new Rect(left, top, width, height);
            var border = new Pen(new SolidColorBrush(Color.FromArgb(60, 0, 0, 0)), 1);
            border.Freeze();
            drawingContext.DrawRoundedRectangle(BadgeRed, border, bubble, height / 2.0, height / 2.0);
            drawingContext.DrawText(text, new Point(
                left + ((width - text.Width) / 2.0),
                top + ((height - text.Height) / 2.0) - 0.5));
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
