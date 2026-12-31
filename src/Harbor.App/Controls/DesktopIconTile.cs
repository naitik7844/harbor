using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Harbor.App.Services;

namespace Harbor.App.Controls;

/// <summary>
/// One macOS-inspired desktop icon: a uniform rounded-square tile with a vertical gradient,
/// top highlight, soft shadow and an original centered glyph, with a centered outlined label
/// underneath. Drawn entirely as WPF vectors so it stays sharp at any DPI.
/// </summary>
internal sealed class DesktopIconTile : FrameworkElement
{
    private const double TileSize = 50;
    private const double TileRadius = 12;
    private const double TileTop = 3;
    private const double LabelTopGap = 3;
    private const double LabelFontSize = 10.8;
    private const double LabelLineHeight = 12.2;

    private static readonly Typeface LabelTypeface = new(
        new FontFamily("Segoe UI Variable Text, Segoe UI, Arial"),
        FontStyles.Normal,
        FontWeights.SemiBold,
        FontStretches.Normal);

    private static readonly Brush LabelBrush = Frozen(Color.FromArgb(0xFF, 0xFA, 0xFC, 0xFF));
    private static readonly Brush LabelOutlineBrush = Frozen(Color.FromArgb(0xE6, 0x0B, 0x12, 0x1C));
    private static readonly Pen LabelOutlinePen = FrozenPen(LabelOutlineBrush, 2.2);
    private static readonly Pen LabelShadowPen = FrozenPen(Frozen(Color.FromArgb(0x66, 0, 0, 0)), 3.0);
    private static readonly Brush GlyphBrush = Frozen(Color.FromArgb(0xFF, 0xFA, 0xFC, 0xFF));
    private static readonly Brush GlyphShadowBrush = Frozen(Color.FromArgb(0x38, 0, 0, 0));
    private static readonly Pen GlyphPen = FrozenPen(GlyphBrush, 1.9);
    private static readonly Pen GlyphShadowPen = FrozenPen(GlyphShadowBrush, 2.2);
    private static readonly Pen FilledGlyphPen = FrozenPen(GlyphBrush, 1.0);
    private static readonly Pen BorderPen = FrozenPen(Frozen(Color.FromArgb(0x8C, 255, 255, 255)), 1.05);
    private static readonly Pen HoverBorderPen = FrozenPen(Frozen(Color.FromArgb(0xDD, 255, 255, 255)), 1.5);
    private static readonly Brush SelectionFill = Frozen(Color.FromArgb(0x3A, 0x3B, 0x82, 0xF6));
    private static readonly Pen SelectionPen = FrozenPen(Frozen(Color.FromArgb(0xC8, 0x8A, 0xBB, 0xFF)), 1.2);
    private static readonly Brush[] ShadowBrushes =
    [
        Frozen(Color.FromArgb(0x10, 0, 0, 0)),
        Frozen(Color.FromArgb(0x16, 0, 0, 0)),
        Frozen(Color.FromArgb(0x1E, 0, 0, 0)),
    ];

    private static readonly Dictionary<DesktopGlyph, GlyphShape> Glyphs = BuildGlyphs();

    private readonly ScaleTransform _hoverScale = new(1, 1);
    private DesktopIconStyle _style;
    private Brush? _background;
    private bool _selected;
    private bool _hovered;

    public string ItemId { get; private set; } = "";
    public string ItemName { get; private set; } = "";

    public event Action<DesktopIconTile, MouseButtonEventArgs>? Pressed;
    public event Action<DesktopIconTile, MouseEventArgs>? Moved;
    public event Action<DesktopIconTile, MouseButtonEventArgs>? Released;

    public DesktopIconTile()
    {
        Cursor = Cursors.Arrow;
        Focusable = false;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        RenderTransformOrigin = new Point(0.5, 0.36);
        RenderTransform = _hoverScale;
    }

    public void Configure(string id, string name, DesktopIconStyle style, double cellWidth, double cellHeight)
    {
        var changed = !string.Equals(ItemId, id, StringComparison.Ordinal)
                      || !string.Equals(ItemName, name, StringComparison.Ordinal)
                      || _style != style;
        ItemId = id;
        ItemName = name;
        if (_style != style)
        {
            _style = style;
            _background = CreateTileBrush(style);
        }

        if (double.IsNaN(Width) || Math.Abs(Width - cellWidth) > 0.01)
        {
            Width = cellWidth;
        }

        if (double.IsNaN(Height) || Math.Abs(Height - cellHeight) > 0.01)
        {
            Height = cellHeight;
        }

        if (changed)
        {
            InvalidateVisual();
        }
    }

    public void SetSelected(bool selected)
    {
        if (_selected == selected)
        {
            return;
        }

        _selected = selected;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        var width = ActualWidth;
        var height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        // Transparent fill so the entire icon cell receives pointer input.
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, width, height));

        if (_selected)
        {
            var highlight = new Rect(3, 1.5, Math.Max(0, width - 6), Math.Max(0, height - 3));
            dc.DrawRoundedRectangle(SelectionFill, SelectionPen, highlight, 10, 10);
        }

        var tileSize = Math.Min(TileSize, Math.Min(width - 16, height - 28));
        if (tileSize <= 10)
        {
            return;
        }

        var tileRect = new Rect((width - tileSize) / 2.0, TileTop, tileSize, tileSize);
        var radius = TileRadius * (tileSize / TileSize);

        // Soft layered drop shadow.
        for (var i = ShadowBrushes.Length; i >= 1; i--)
        {
            var grow = i * 1.25;
            dc.DrawRoundedRectangle(
                ShadowBrushes[i - 1],
                null,
                new Rect(
                    tileRect.X - grow,
                    tileRect.Y - grow + 2.1,
                    tileRect.Width + (grow * 2),
                    tileRect.Height + (grow * 2)),
                radius + grow,
                radius + grow);
        }

        var geometry = new RectangleGeometry(tileRect, radius, radius);
        dc.DrawGeometry(_background ?? Brushes.SteelBlue, null, geometry);

        // Top highlight inside the rounded tile.
        dc.PushClip(geometry);
        var gloss = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0x66, 255, 255, 255), 0),
                new GradientStop(Color.FromArgb(0x18, 255, 255, 255), 0.48),
                new GradientStop(Color.FromArgb(0x00, 255, 255, 255), 1),
            },
        };
        gloss.Freeze();
        dc.DrawRectangle(gloss, null, new Rect(tileRect.X, tileRect.Y, tileRect.Width, tileRect.Height * 0.55));
        dc.Pop();

        dc.DrawRoundedRectangle(null, _hovered ? HoverBorderPen : BorderPen, tileRect, radius, radius);

        DrawGlyph(dc, tileRect, _style.Glyph);
        DrawLabel(dc, width, height, tileRect);
    }

    private void DrawGlyph(DrawingContext dc, Rect tileRect, DesktopGlyph glyph)
    {
        if (!Glyphs.TryGetValue(glyph, out var shape))
        {
            shape = Glyphs[DesktopGlyph.App];
        }

        var glyphSize = tileRect.Width * 0.52;
        var scale = glyphSize / 24.0;
        var offsetX = tileRect.X + ((tileRect.Width - glyphSize) / 2.0);
        var offsetY = tileRect.Y + ((tileRect.Height - glyphSize) / 2.0);

        dc.PushTransform(new TranslateTransform(offsetX, offsetY));
        dc.PushTransform(new ScaleTransform(scale, scale));

        dc.PushTransform(new TranslateTransform(0, 0.9));
        DrawShape(dc, shape, useShadow: true);
        dc.Pop();

        DrawShape(dc, shape, useShadow: false);
        dc.Pop();
        dc.Pop();
    }

    private static void DrawShape(DrawingContext dc, GlyphShape shape, bool useShadow)
    {
        if (shape.Filled)
        {
            var brush = useShadow ? GlyphShadowBrush : GlyphBrush;
            dc.DrawGeometry(brush, useShadow ? null : FilledGlyphPen, shape.Geometry);
        }
        else
        {
            dc.DrawGeometry(null, useShadow ? GlyphShadowPen : GlyphPen, shape.Geometry);
        }
    }

    private void DrawLabel(DrawingContext dc, double width, double height, Rect tileRect)
    {
        if (string.IsNullOrWhiteSpace(ItemName))
        {
            return;
        }

        var labelTop = tileRect.Bottom + LabelTopGap;
        var labelHeight = Math.Max(0, height - labelTop - 1);
        if (labelHeight <= 0)
        {
            return;
        }

        var maxTextWidth = Math.Max(24, width - 6);
        var formatted = new FormattedText(
            ItemName,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            LabelTypeface,
            LabelFontSize,
            LabelBrush,
            VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            TextAlignment = TextAlignment.Center,
            Trimming = TextTrimming.CharacterEllipsis,
            MaxTextWidth = maxTextWidth,
            MaxLineCount = 2,
            LineHeight = LabelLineHeight,
        };

        var originX = (width - maxTextWidth) / 2.0;
        var textGeometry = formatted.BuildGeometry(new Point(originX, labelTop));

        dc.PushClip(new RectangleGeometry(new Rect(0, labelTop, width, labelHeight)));

        // Dark halo/shadow keeps the centered system-font label readable on bright or busy wallpapers.
        dc.PushTransform(new TranslateTransform(0, 1.0));
        dc.DrawGeometry(LabelOutlineBrush, LabelShadowPen, textGeometry);
        dc.Pop();

        dc.DrawGeometry(LabelOutlineBrush, LabelOutlinePen, textGeometry);
        dc.DrawGeometry(LabelBrush, null, textGeometry);
        dc.Pop();
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        _hovered = true;
        AnimateScale(1.055);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _hovered = false;
        AnimateScale(1.0);
        InvalidateVisual();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Pressed?.Invoke(this, e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Moved?.Invoke(this, e);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        Released?.Invoke(this, e);
    }

    private void AnimateScale(double target)
    {
        var animation = new DoubleAnimation(target, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
        };
        animation.Freeze();
        _hoverScale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
        _hoverScale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
    }

    private static Brush CreateTileBrush(DesktopIconStyle style)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0.15, 0),
            EndPoint = new Point(0.85, 1),
            GradientStops =
            {
                new GradientStop(style.Top, 0),
                new GradientStop(style.Bottom, 1),
            },
        };
        brush.Freeze();
        return brush;
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
            LineJoin = PenLineJoin.Round,
        };
        pen.Freeze();
        return pen;
    }

    private static Dictionary<DesktopGlyph, GlyphShape> BuildGlyphs()
    {
        GlyphShape Stroke(string data) => new(Parse(data), Filled: false);
        GlyphShape Fill(string data) => new(Parse(data), Filled: true);

        return new Dictionary<DesktopGlyph, GlyphShape>
        {
            [DesktopGlyph.App] = Stroke("M5 4.5 H19 A1.5 1.5 0 0 1 20.5 6 V18 A1.5 1.5 0 0 1 19 19.5 H5 A1.5 1.5 0 0 1 3.5 18 V6 A1.5 1.5 0 0 1 5 4.5 Z M8 8.5 H10.5 V11 H8 Z M13.5 8.5 H16 V11 H13.5 Z M8 13 H10.5 V15.5 H8 Z M13.5 13 H16 V15.5 H13.5 Z"),
            [DesktopGlyph.Code] = Stroke("M8.5 6.5 L3.5 12 L8.5 17.5 M15.5 6.5 L20.5 12 L15.5 17.5 M13.6 4.8 L10.4 19.2"),
            [DesktopGlyph.Compass] = Stroke("M12 3 A9 9 0 1 0 12 21 A9 9 0 1 0 12 3 Z M15.6 8.4 L13.6 13.6 L8.4 15.6 L10.4 10.4 Z"),
            [DesktopGlyph.Globe] = Stroke("M12 3 A9 9 0 1 0 12 21 A9 9 0 1 0 12 3 Z M3 12 H21 M12 3 C8.5 7 8.5 17 12 21 C15.5 17 15.5 7 12 3"),
            [DesktopGlyph.Shield] = Stroke("M12 3 L19 5.8 V11.5 C19 16 16.2 19.2 12 21 C7.8 19.2 5 16 5 11.5 V5.8 Z"),
            [DesktopGlyph.Terminal] = Stroke("M5 5.5 H19 A1.8 1.8 0 0 1 20.8 7.3 V16.7 A1.8 1.8 0 0 1 19 18.5 H5 A1.8 1.8 0 0 1 3.2 16.7 V7.3 A1.8 1.8 0 0 1 5 5.5 Z M7 9.5 L10 12 L7 14.5 M12.5 14.8 H17"),
            [DesktopGlyph.Play] = Fill("M8.5 5.5 L19 12 L8.5 18.5 Z"),
            [DesktopGlyph.Archive] = Stroke("M4 5 H20 V9 H4 Z M5.8 9 V19 H18.2 V9 M9.5 13 H14.5"),
            [DesktopGlyph.Branch] = Stroke("M7 8 V16 M17 11 V12 C17 14.8 14.8 16 11.5 16 H8 M5 6 A2 2 0 1 0 9 6 A2 2 0 1 0 5 6 Z M5 18 A2 2 0 1 0 9 18 A2 2 0 1 0 5 18 Z M15 9 A2 2 0 1 0 19 9 A2 2 0 1 0 15 9 Z"),
            [DesktopGlyph.Refresh] = Stroke("M19.5 9 A8 8 0 1 0 20 14.5 M19.5 4.5 V9 H15"),
            [DesktopGlyph.Speaker] = Stroke("M4 9.5 H8 L13 5.5 V18.5 L8 14.5 H4 Z M15.8 9.2 A4 4 0 0 1 15.8 14.8 M18.4 6.8 A7.2 7.2 0 0 1 18.4 17.2"),
            [DesktopGlyph.Phone] = Stroke("M8 3 H16 A1.5 1.5 0 0 1 17.5 4.5 V19.5 A1.5 1.5 0 0 1 16 21 H8 A1.5 1.5 0 0 1 6.5 19.5 V4.5 A1.5 1.5 0 0 1 8 3 Z M10.5 18 H13.5"),
            [DesktopGlyph.Sparkle] = Stroke("M12 3 L14 9.5 L20.5 12 L14 14.5 L12 21 L10 14.5 L3.5 12 L10 9.5 Z M18.5 4.5 V8 M16.75 6.25 H20.25"),
            [DesktopGlyph.Folder] = Stroke("M3.5 7 A2 2 0 0 1 5.5 5 H9.5 L11.5 7.5 H18.5 A2 2 0 0 1 20.5 9.5 V17 A2 2 0 0 1 18.5 19 H5.5 A2 2 0 0 1 3.5 17 Z"),
            [DesktopGlyph.Image] = Stroke("M4 4.5 H20 A1.6 1.6 0 0 1 21.6 6.1 V17.9 A1.6 1.6 0 0 1 20 19.5 H4 A1.6 1.6 0 0 1 2.4 17.9 V6.1 A1.6 1.6 0 0 1 4 4.5 Z M5.8 16 L9.8 11.2 L13 14.4 L15.2 12.2 L18.6 16 M15.8 8.8 A1.25 1.25 0 1 0 18.3 8.8 A1.25 1.25 0 1 0 15.8 8.8 Z"),
            [DesktopGlyph.Document] = Stroke("M6 3 H14 L19 8 V21 H6 Z M14 3 V8 H19 M8.8 12 H16.2 M8.8 15.5 H16.2"),
            [DesktopGlyph.Text] = Stroke("M5 6 H19 M12 6 V19 M8.5 19 H15.5"),
            [DesktopGlyph.Database] = Stroke("M5 6 C5 4.2 8.1 3 12 3 C15.9 3 19 4.2 19 6 V18 C19 19.8 15.9 21 12 21 C8.1 21 5 19.8 5 18 Z M5 6 C5 7.8 8.1 9 12 9 C15.9 9 19 7.8 19 6 M5 12 C5 13.8 8.1 15 12 15 C15.9 15 19 13.8 19 12"),
            [DesktopGlyph.Computer] = Stroke("M4.5 4 H19.5 A1.6 1.6 0 0 1 21.1 5.6 V15.2 A1.6 1.6 0 0 1 19.5 16.8 H4.5 A1.6 1.6 0 0 1 2.9 15.2 V5.6 A1.6 1.6 0 0 1 4.5 4 Z M9 21 H15 M12 16.8 V21"),
            [DesktopGlyph.Trash] = Stroke("M5 7 H19 M9.2 7 V5.2 A1.2 1.2 0 0 1 10.4 4 H13.6 A1.2 1.2 0 0 1 14.8 5.2 V7 M6.5 7 L7.5 20 H16.5 L17.5 7 M10 11 V16 M14 11 V16"),
            [DesktopGlyph.Gear] = Stroke("M12 8.6 A3.4 3.4 0 1 0 12 15.4 A3.4 3.4 0 1 0 12 8.6 Z M12 2.8 V5 M12 19 V21.2 M2.8 12 H5 M19 12 H21.2 M5.5 5.5 L7 7 M17 17 L18.5 18.5 M18.5 5.5 L17 7 M7 17 L5.5 18.5"),
        };
    }

    private static Geometry Parse(string data)
    {
        var geometry = Geometry.Parse(data);
        geometry.Freeze();
        return geometry;
    }

    private readonly record struct GlyphShape(Geometry Geometry, bool Filled);
}
