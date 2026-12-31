using System.Windows;
using System.Windows.Media;
using Harbor.App.Services;

namespace Harbor.App.Controls;

/// <summary>Thin vertical divider between the Dock's apps and its Trash, like macOS.</summary>
internal sealed class DockSeparatorElement : FrameworkElement
{
    private Brush _brush = Brushes.Gray;

    public DockSeparatorElement()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
    }

    public void ApplyTheme(ThemePalette palette)
    {
        _brush = palette.DockSeparator;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        if (ActualHeight <= 0 || ActualWidth <= 0)
        {
            return;
        }

        var pen = new Pen(_brush, 1.0);
        pen.Freeze();
        if (ActualWidth > ActualHeight)
        {
            // Side Dock: the divider runs horizontally between the apps and the Trash.
            var width = ActualWidth * 0.74;
            var left = (ActualWidth - width) / 2.0;
            var y = Math.Round(ActualHeight / 2.0) + 0.5;
            drawingContext.DrawLine(pen, new Point(left, y), new Point(left + width, y));
            return;
        }

        var height = ActualHeight * 0.74;
        var top = (ActualHeight - height) / 2.0;
        var x = Math.Round(ActualWidth / 2.0) + 0.5;
        drawingContext.DrawLine(pen, new Point(x, top), new Point(x, top + height));
    }
}
