using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Harbor.App.Services;

/// <summary>
/// Paints Windows shell icons into a Big Sur-style rounded tile so every app in the
/// Dock and Launchpad shares the same silhouette, glass highlight and soft shadow —
/// even when the app is not covered by the bundled Mac icon pack.
/// </summary>
internal static class MacIconStyler
{
    // Matches the content box used by the bundled 256 px Big Sur PNGs (their visible
    // tile sits around 24..232 with a soft shadow bleeding toward the canvas edges).
    private const double TileLeft = 22;
    private const double TileTop = 22;
    private const double TileSize = 212;
    private const double TileRadius = 49;
    private const double TileRight = TileLeft + TileSize;
    private const double TileBottom = TileTop + TileSize;

    /// <summary>Maps the legacy 8..248 drawing box used by Finder/Launcher/Trash onto the shared tile box.</summary>
    public static readonly Transform ContentTransform = CreateContentTransform();

    public static BitmapSource Style(BitmapSource source, string? look = null)
    {
        try
        {
            var mode = look?.Trim().ToLowerInvariant() ?? "";
            if (mode == "original")
            {
                return source;
            }

            var explicitLook = mode is "white" or "dark" or "brand";
            var bgra = source.Format == PixelFormats.Bgra32
                ? source
                : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            var width = bgra.PixelWidth;
            var height = bgra.PixelHeight;
            if (width <= 0 || height <= 0)
            {
                return source;
            }

            var pixels = new byte[width * height * 4];
            bgra.CopyPixels(pixels, width * 4, 0);

            var minX = width;
            var minY = height;
            var maxX = -1;
            var maxY = -1;
            long solidCount = 0;
            double redSum = 0;
            double greenSum = 0;
            double blueSum = 0;
            long colorCount = 0;

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var i = ((y * width) + x) * 4;
                    var alpha = pixels[i + 3];
                    if (alpha <= 24)
                    {
                        continue;
                    }

                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;

                    if (alpha > 160)
                    {
                        solidCount++;
                        var weight = alpha / 255.0;
                        blueSum += pixels[i] * weight;
                        greenSum += pixels[i + 1] * weight;
                        redSum += pixels[i + 2] * weight;
                        colorCount++;
                    }
                }
            }

            if (maxX < minX || maxY < minY || colorCount == 0)
            {
                return source;
            }

            var bboxWidth = maxX - minX + 1;
            var bboxHeight = maxY - minY + 1;
            var fill = solidCount / (double)(bboxWidth * bboxHeight);
            var fullBleed = bboxWidth >= width * 0.55
                && bboxHeight >= height * 0.62
                && fill >= 0.52;

            var crop = new Int32Rect(minX, minY, bboxWidth, bboxHeight);
            BitmapSource icon = crop.X == 0 && crop.Y == 0 && crop.Width == width && crop.Height == height
                ? bgra
                : new CroppedBitmap(bgra, crop);

            var averageRed = redSum / colorCount;
            var averageGreen = greenSum / colorCount;
            var averageBlue = blueSum / colorCount;
            var luminance = ((0.2126 * averageRed) + (0.7152 * averageGreen) + (0.0722 * averageBlue)) / 255.0;

            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var dc = visual.RenderOpen())
            {
                DrawShadow(dc);

                var tile = new Rect(TileLeft, TileTop, TileSize, TileSize);
                var tileGeometry = new RectangleGeometry(tile, TileRadius, TileRadius);
                var (top, bottom) = explicitLook
                    ? LookColors(mode, averageRed, averageGreen, averageBlue, luminance)
                    : TileColors(averageRed, averageGreen, averageBlue, luminance, fullBleed);
                var background = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(0, 1),
                    GradientStops =
                    {
                        new GradientStop(top, 0),
                        new GradientStop(bottom, 1),
                    },
                };
                background.Freeze();
                dc.DrawGeometry(background, null, tileGeometry);

                dc.PushClip(tileGeometry);
                var target = fullBleed && !explicitLook
                    ? tile
                    : FitCentered(crop.Width, crop.Height, TileSize * (explicitLook ? 0.70 : 0.68));
                dc.DrawImage(icon, target);
                DrawGlass(dc, tileGeometry);
                dc.Pop();

                var border = new Pen(new SolidColorBrush(Color.FromArgb(0x72, 255, 255, 255)), 1.35);
                border.Freeze();
                dc.DrawRoundedRectangle(
                    null,
                    border,
                    new Rect(TileLeft + 0.8, TileTop + 0.8, TileSize - 1.6, TileSize - 1.6),
                    TileRadius - 0.8,
                    TileRadius - 0.8);
            }

            var bitmap = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception)
        {
            return source;
        }
    }

    public static BitmapSource CreateLetterTile(string name)
    {
        var hue = Math.Abs(name.GetHashCode(StringComparison.OrdinalIgnoreCase)) % 360;
        var top = ColorFromHsl(hue, 0.58, 0.62);
        var bottom = ColorFromHsl(hue, 0.62, 0.42);

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            DrawShadow(dc);
            var tile = new Rect(TileLeft, TileTop, TileSize, TileSize);
            var tileGeometry = new RectangleGeometry(tile, TileRadius, TileRadius);
            var background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops =
                {
                    new GradientStop(top, 0),
                    new GradientStop(bottom, 1),
                },
            };
            background.Freeze();
            dc.DrawGeometry(background, null, tileGeometry);

            dc.PushClip(tileGeometry);
            DrawGlass(dc, tileGeometry);
            dc.Pop();

            var text = string.IsNullOrWhiteSpace(name) ? "?" : name.Trim()[..1].ToUpperInvariant();
            var fontSize = TileSize * 0.54;
            var formatted = new FormattedText(
                text,
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(
                    new FontFamily("Segoe UI Variable Display, Segoe UI"),
                    FontStyles.Normal,
                    FontWeights.SemiBold,
                    FontStretches.Normal),
                fontSize,
                Brushes.White,
                1.0);
            var textX = TileLeft + ((TileSize - formatted.Width) / 2.0);
            var textY = TileTop + ((TileSize - formatted.Height) / 2.0) - 1;
            var shadowText = new FormattedText(
                text,
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(
                    new FontFamily("Segoe UI Variable Display, Segoe UI"),
                    FontStyles.Normal,
                    FontWeights.SemiBold,
                    FontStretches.Normal),
                fontSize,
                new SolidColorBrush(Color.FromArgb(0x38, 0, 0, 0)),
                1.0);
            dc.DrawText(shadowText, new Point(textX, textY + 2));
            dc.DrawText(formatted, new Point(textX, textY));

            var border = new Pen(new SolidColorBrush(Color.FromArgb(0x72, 255, 255, 255)), 1.35);
            border.Freeze();
            dc.DrawRoundedRectangle(
                null,
                border,
                new Rect(TileLeft + 0.8, TileTop + 0.8, TileSize - 1.6, TileSize - 1.6),
                TileRadius - 0.8,
                TileRadius - 0.8);
        }

        var bitmap = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Distinct blue pulse tile for Resource Monitor (Performance Monitor keeps its gauge).</summary>
    public static BitmapSource CreateResourceMonitorIcon()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            DrawShadow(dc);

            var tile = new Rect(TileLeft, TileTop, TileSize, TileSize);
            var tileGeometry = new RectangleGeometry(tile, TileRadius, TileRadius);
            var background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0.35, 1),
                GradientStops =
                {
                    new GradientStop(Color.FromRgb(0x35, 0x96, 0xF2), 0),
                    new GradientStop(Color.FromRgb(0x16, 0x66, 0xD8), 0.55),
                    new GradientStop(Color.FromRgb(0x0B, 0x3F, 0xA8), 1),
                },
            };
            background.Freeze();
            dc.DrawGeometry(background, null, tileGeometry);

            dc.PushClip(tileGeometry);
            DrawGlass(dc, tileGeometry);

            var pulse = new StreamGeometry();
            using (var g = pulse.Open())
            {
                g.BeginFigure(new Point(48, 134), false, false);
                g.LineTo(new Point(84, 134), true, true);
                g.LineTo(new Point(101, 94), true, true);
                g.LineTo(new Point(120, 174), true, true);
                g.LineTo(new Point(138, 112), true, true);
                g.LineTo(new Point(151, 134), true, true);
                g.LineTo(new Point(208, 134), true, true);
            }

            pulse.Freeze();
            var glowPen = new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)), 18)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round,
            };
            glowPen.Freeze();
            dc.DrawGeometry(null, glowPen, pulse);
            var pulsePen = new Pen(Brushes.White, 12)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round,
            };
            pulsePen.Freeze();
            dc.DrawGeometry(null, pulsePen, pulse);
            dc.Pop();

            var border = new Pen(new SolidColorBrush(Color.FromArgb(0x72, 255, 255, 255)), 1.35);
            border.Freeze();
            dc.DrawRoundedRectangle(
                null,
                border,
                new Rect(TileLeft + 0.8, TileTop + 0.8, TileSize - 1.6, TileSize - 1.6),
                TileRadius - 0.8,
                TileRadius - 0.8);
        }

        var bitmap = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        RenderOptions.SetBitmapScalingMode(bitmap, BitmapScalingMode.HighQuality);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>A Big Sur-style translucent wire-mesh Trash can for the right end of the Dock.</summary>
    public static BitmapSource CreateTrashIcon(bool full)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(ContentTransform);

            // Ground shadow.
            for (var i = 5; i >= 1; i--)
            {
                var grow = i * 2.2;
                var alpha = (byte)(i * 3);
                dc.DrawEllipse(
                    new SolidColorBrush(Color.FromArgb(alpha, 0, 0, 0)),
                    null,
                    new Point(128, 224),
                    62 + grow,
                    10 + grow * 0.32);
            }

            // Papers peeking out when the Recycle Bin has items.
            if (full)
            {
                DrawPaper(dc, new Point(96, 74), 15, Color.FromRgb(0xFF, 0xFD, 0xF7), -18);
                DrawPaper(dc, new Point(158, 68), 17, Color.FromRgb(0xD7, 0xEA, 0xFF), 14);
                DrawPaper(dc, new Point(127, 62), 19, Color.FromRgb(0xFF, 0xFF, 0xFF), -4);
            }

            // Bin body.
            var body = new StreamGeometry();
            using (var g = body.Open())
            {
                g.BeginFigure(new Point(70, 92), true, true);
                g.LineTo(new Point(186, 92), true, false);
                g.LineTo(new Point(176, 207), true, false);
                g.QuadraticBezierTo(new Point(174, 219), new Point(162, 219), true, false);
                g.LineTo(new Point(94, 219), true, false);
                g.QuadraticBezierTo(new Point(82, 219), new Point(80, 207), true, false);
                g.LineTo(new Point(70, 92), true, false);
            }

            body.Freeze();
            var bodyBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 0),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0xF0, 0xFA, 0xFC, 0xFF), 0),
                    new GradientStop(Color.FromArgb(0xE8, 0xC9, 0xD1, 0xDE), 0.18),
                    new GradientStop(Color.FromArgb(0xF5, 0xF9, 0xFC, 0xFF), 0.5),
                    new GradientStop(Color.FromArgb(0xE8, 0xCC, 0xD3, 0xDF), 0.82),
                    new GradientStop(Color.FromArgb(0xF0, 0xEB, 0xEF, 0xF6), 1),
                },
            };
            bodyBrush.Freeze();
            dc.DrawGeometry(bodyBrush, null, body);

            // Vertical mesh slats clipped to the tapered body.
            dc.PushClip(body);
            for (var i = -4; i <= 4; i++)
            {
                var topX = 128 + (i * 12.5);
                var bottomX = 128 + (i * 10.8);
                var slot = new Pen(new SolidColorBrush(Color.FromArgb(0x52, 0x6E, 0x7A, 0x8E)), 3.0)
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round,
                };
                slot.Freeze();
                dc.DrawLine(slot, new Point(topX, 100), new Point(bottomX, 214));

                var glint = new Pen(new SolidColorBrush(Color.FromArgb(0xA0, 0xFF, 0xFF, 0xFF)), 1.2)
                {
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round,
                };
                glint.Freeze();
                dc.DrawLine(glint, new Point(topX + 2.2, 100), new Point(bottomX + 2.2, 214));
            }

            var sideGloss = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 0),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0x6A, 0xFF, 0xFF, 0xFF), 0),
                    new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.32),
                    new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.7),
                    new GradientStop(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF), 1),
                },
            };
            sideGloss.Freeze();
            dc.DrawRectangle(sideGloss, null, new Rect(64, 92, 128, 130));
            dc.Pop();

            // Top rim and opening.
            var opening = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0xC8, 0x73, 0x7D, 0x8F), 0),
                    new GradientStop(Color.FromArgb(0xB8, 0xA9, 0xB3, 0xC3), 1),
                },
            };
            opening.Freeze();
            dc.DrawEllipse(opening, null, new Point(128, 87), 61, 14);

            var rimBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0xFF, 0xFC, 0xFD, 0xFF), 0),
                    new GradientStop(Color.FromArgb(0xF2, 0xD9, 0xDF, 0xE9), 1),
                },
            };
            rimBrush.Freeze();
            var rimPen = new Pen(new SolidColorBrush(Color.FromArgb(0x85, 0x8C, 0x97, 0xA8)), 1.4);
            rimPen.Freeze();
            dc.DrawRoundedRectangle(rimBrush, rimPen, new Rect(61, 76, 134, 26), 13, 13);

            var rimHighlight = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF), 0),
                    new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 1),
                },
            };
            rimHighlight.Freeze();
            dc.DrawRoundedRectangle(rimHighlight, null, new Rect(65, 77.5, 126, 11), 7, 7);

            dc.Pop();
        }

        var bitmap = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        RenderOptions.SetBitmapScalingMode(bitmap, BitmapScalingMode.HighQuality);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static void DrawPaper(DrawingContext dc, Point center, double radius, Color color, double angle)
    {
        dc.PushTransform(new RotateTransform(angle, center.X, center.Y));
        var fill = new SolidColorBrush(color);
        fill.Freeze();
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(0x80, 0x7C, 0x85, 0x95)), 1.1);
        pen.Freeze();

        var geometry = new StreamGeometry();
        using (var g = geometry.Open())
        {
            g.BeginFigure(new Point(center.X - radius, center.Y + radius * 0.15), true, true);
            g.LineTo(new Point(center.X - radius * 0.72, center.Y - radius * 0.72), true, false);
            g.LineTo(new Point(center.X - radius * 0.05, center.Y - radius), true, false);
            g.LineTo(new Point(center.X + radius * 0.78, center.Y - radius * 0.62), true, false);
            g.LineTo(new Point(center.X + radius, center.Y + radius * 0.1), true, false);
            g.LineTo(new Point(center.X + radius * 0.52, center.Y + radius * 0.8), true, false);
            g.LineTo(new Point(center.X - radius * 0.38, center.Y + radius * 0.78), true, false);
            g.Close();
        }

        geometry.Freeze();
        dc.DrawGeometry(fill, pen, geometry);

        var crease = new Pen(new SolidColorBrush(Color.FromArgb(0x55, 0x6E, 0x78, 0x88)), 1.0);
        crease.Freeze();
        dc.DrawLine(crease, new Point(center.X - radius * 0.2, center.Y - radius * 0.6), new Point(center.X - radius * 0.42, center.Y + radius * 0.2));
        dc.DrawLine(crease, new Point(center.X + radius * 0.35, center.Y - radius * 0.45), new Point(center.X + radius * 0.1, center.Y + radius * 0.3));
        dc.Pop();
    }

    private static (Color Top, Color Bottom) LookColors(
        string mode,
        double red,
        double green,
        double blue,
        double luminance)
    {
        if (mode == "white")
        {
            return (Color.FromRgb(0xFB, 0xFC, 0xFF), Color.FromRgb(0xDF, 0xE4, 0xEE));
        }

        if (mode == "dark")
        {
            return (Color.FromRgb(0x4B, 0x52, 0x61), Color.FromRgb(0x24, 0x28, 0x32));
        }

        // "brand": a saturated tile based on the icon's dominant colour; white/very dark glyphs
        // fall back to a clean blue tile so they stay legible.
        var average = Color.FromRgb((byte)red, (byte)green, (byte)blue);
        var max = Math.Max(red, Math.Max(green, blue));
        var min = Math.Min(red, Math.Min(green, blue));
        var saturation = max <= 0 ? 0 : (max - min) / max;
        if (luminance > 0.82 || luminance < 0.14 || saturation < 0.12)
        {
            return (Color.FromRgb(0x4F, 0x9B, 0xFF), Color.FromRgb(0x1D, 0x5F, 0xD8));
        }

        return (
            Mix(Color.FromRgb(0xFF, 0xFF, 0xFF), average, 0.28),
            Mix(Color.FromRgb(0x00, 0x00, 0x00), average, 0.62));
    }

    private static (Color Top, Color Bottom) TileColors(
        double red,
        double green,
        double blue,
        double luminance,
        bool fullBleed)
    {
        var average = Color.FromRgb((byte)red, (byte)green, (byte)blue);
        if (luminance > 0.80)
        {
            // White / very light glyph: dark glass tile.
            return (
                Mix(Color.FromRgb(0x4B, 0x52, 0x61), average, 0.14),
                Mix(Color.FromRgb(0x26, 0x2A, 0x34), average, 0.10));
        }

        if (fullBleed)
        {
            // Mostly covered by the source icon already; a near-neutral tile fills only
            // the transparent corners so the result always has a rounded silhouette.
            return (
                Mix(Color.FromRgb(0xF8, 0xFA, 0xFF), average, 0.10),
                Mix(Color.FromRgb(0xDB, 0xE1, 0xEC), average, 0.16));
        }

        if (luminance < 0.16)
        {
            return (Color.FromRgb(0xF8, 0xFA, 0xFF), Color.FromRgb(0xDD, 0xE3, 0xEE));
        }

        return (
            Mix(Color.FromRgb(0xFF, 0xFF, 0xFF), average, 0.16),
            Mix(Color.FromRgb(0xFF, 0xFF, 0xFF), average, 0.42));
    }

    private static Color Mix(Color a, Color b, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        return Color.FromRgb(
            (byte)Math.Round((a.R * (1 - amount)) + (b.R * amount)),
            (byte)Math.Round((a.G * (1 - amount)) + (b.G * amount)),
            (byte)Math.Round((a.B * (1 - amount)) + (b.B * amount)));
    }

    private static Rect FitCentered(double sourceWidth, double sourceHeight, double boxSize)
    {
        var scale = Math.Min(boxSize / sourceWidth, boxSize / sourceHeight);
        var width = sourceWidth * scale;
        var height = sourceHeight * scale;
        return new Rect(
            TileLeft + ((TileSize - width) / 2.0),
            TileTop + ((TileSize - height) / 2.0),
            width,
            height);
    }

    private static void DrawShadow(DrawingContext dc)
    {
        for (var i = 10; i >= 1; i--)
        {
            var grow = i * 0.9;
            var alpha = (byte)Math.Clamp((int)((11 - i) * 1.8), 1, 20);
            var brush = new SolidColorBrush(Color.FromArgb(alpha, 0, 0, 0));
            brush.Freeze();
            dc.DrawRoundedRectangle(
                brush,
                null,
                new Rect(
                    TileLeft - grow,
                    TileTop - grow + 2.5,
                    TileSize + (grow * 2),
                    TileSize + (grow * 2)),
                TileRadius + grow,
                TileRadius + grow);
        }
    }

    private static void DrawGlass(DrawingContext dc, Geometry tileGeometry)
    {
        var gloss = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0x46, 0xFF, 0xFF, 0xFF), 0),
                new GradientStop(Color.FromArgb(0x12, 0xFF, 0xFF, 0xFF), 0.42),
                new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.55),
                new GradientStop(Color.FromArgb(0x16, 0x00, 0x00, 0x00), 1),
            },
        };
        gloss.Freeze();
        dc.DrawGeometry(gloss, null, tileGeometry);
    }

    private static Transform CreateContentTransform()
    {
        const double scale = TileSize / 240.0;
        var group = new TransformGroup();
        group.Children.Add(new ScaleTransform(scale, scale));
        group.Children.Add(new TranslateTransform(TileLeft - (8 * scale), TileTop - (8 * scale)));
        group.Freeze();
        return group;
    }

    private static Color ColorFromHsl(double h, double s, double l)
    {
        var c = (1 - Math.Abs((2 * l) - 1)) * s;
        var x = c * (1 - Math.Abs(((h / 60.0) % 2) - 1));
        var m = l - (c / 2);
        (double r, double g, double b) = h switch
        {
            < 60 => (c, x, 0.0),
            < 120 => (x, c, 0.0),
            < 180 => (0.0, c, x),
            < 240 => (0.0, x, c),
            < 300 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }
}
