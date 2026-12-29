using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Harbor.App.Controls;

/// <summary>One app cell in Launchpad: icon, up to two lines of label, and a selection highlight.</summary>
internal sealed class LaunchpadTile : FrameworkElement
{
    public const double CellWidthExtra = 40;
    public const double CellHeightExtra = 54;
    private const double IconTop = 10;
    private const double LabelFontSize = 12;
    private const double LabelTopGap = 6;

    private static readonly Brush SelectedFill = Frozen(Color.FromArgb((byte)0x30, 255, 255, 255));
    private static readonly Brush SelectedBorder = Frozen(Color.FromArgb((byte)0x55, 255, 255, 255));
    private static readonly Brush LabelBrush = Frozen(Color.FromArgb((byte)0xF2, 244, 248, 255));
    private static readonly Typeface LabelTypeface = new(
        new FontFamily("Segoe UI Variable Text, Segoe UI"),
        FontStyles.Normal,
        FontWeights.SemiBold,
        FontStretches.Normal);

    public ImageSource? Icon { get; set; }
    public string Label { get; set; } = "";
    public double IconSize { get; set; } = 72;
    public bool IsSelected { get; set; }

    public event EventHandler? Activated;
    public event EventHandler? Hovered;

    public LaunchpadTile()
    {
        Cursor = Cursors.Hand;
        Focusable = false;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
    }

    public void SetSelected(bool selected)
    {
        if (IsSelected == selected)
        {
            return;
        }

        IsSelected = selected;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize)
        => new(IconSize + CellWidthExtra, IconSize + CellHeightExtra);

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        // Transparent fill so the whole cell is hit-testable.
        drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));

        if (IsSelected)
        {
            var highlight = new Rect(3, 3, Math.Max(0, width - 6), Math.Max(0, height - 6));
            drawingContext.DrawRoundedRectangle(SelectedFill, new Pen(SelectedBorder, 1.0), highlight, 16, 16);
        }

        if (Icon is not null)
        {
            drawingContext.DrawImage(Icon, new Rect((width - IconSize) / 2.0, IconTop, IconSize, IconSize));
        }

        if (string.IsNullOrWhiteSpace(Label))
        {
            return;
        }

        // Two lines of text: cell height - icon area - label gap - bottom padding.
        var labelTop = IconTop + IconSize + LabelTopGap;
        var labelHeight = Math.Max(0, height - labelTop - 4);
        if (labelHeight <= 0)
        {
            return;
        }

        var formatted = new FormattedText(
            Label,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            LabelTypeface,
            LabelFontSize,
            LabelBrush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            TextAlignment = TextAlignment.Center,
            Trimming = TextTrimming.CharacterEllipsis,
            MaxTextWidth = Math.Max(24, width - 16),
            MaxLineCount = 2,
            LineHeight = LabelFontSize * 1.32,
        };

        drawingContext.PushClip(new RectangleGeometry(new Rect(0, labelTop, width, labelHeight)));
        drawingContext.DrawText(formatted, new Point((width - formatted.MaxTextWidth) / 2.0, labelTop));
        drawingContext.Pop();
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        Hovered?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (CaptureMouse())
        {
            e.Handled = true;
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        if (new Rect(0, 0, ActualWidth, ActualHeight).Contains(e.GetPosition(this)))
        {
            Activated?.Invoke(this, EventArgs.Empty);
        }

        e.Handled = true;
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
