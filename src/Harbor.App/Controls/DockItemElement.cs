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

    public ImageSource? Icon { get; set; }
    public bool IsRunning { get; set; }
    public bool IsActive { get; set; }

    /// <summary>App name shown in the macOS-style tooltip bubble above the icon.</summary>
    public string Label { get; set; } = "";

    public event EventHandler? Clicked;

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

    public void UpdateState(ImageSource? icon, bool running, bool active)
    {
        Icon = icon;
        IsRunning = running;
        IsActive = active;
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
            var center = new Point(ActualWidth / 2.0, ActualHeight - (dotZone / 2.0));
            drawingContext.DrawEllipse(IsActive ? _dotActive : _dotRunning, null, center, radius, radius);
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_pressed)
        {
            _pressed = false;
            InvalidateVisual();
        }

        // Capture keeps the release on the icon that received the press even while the dock is
        // re-arranging itself for magnification. Release outside the icon cancels the click.
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        var position = e.GetPosition(this);
        if (new Rect(0, 0, ActualWidth, ActualHeight).Contains(position))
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
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_pressed)
        {
            _pressed = false;
            InvalidateVisual();
        }
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
