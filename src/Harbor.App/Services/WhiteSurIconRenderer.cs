using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Harbor.App.Services;

/// <summary>
/// Port of the upstream Harbor WhiteSur icon renderer (MIT, Copyright (c) 2026 Hritik Sharma).
/// Turns any shell icon into a consistent macOS-style squircle:
/// - full-bleed icons are reshaped to the squircle,
/// - single-colour logos become a white silhouette on their brand-colour tile,
/// - multi-colour logos sit on a clean white or dark tile,
/// - known brands use the same look as WhiteSur.
/// </summary>
internal static class WhiteSurIconRenderer
{
    // Shared 256 px canvas content box used by the bundled icons and built-in vectors.
    private const double TileLeft = 22;
    private const double TileTop = 22;
    private const double TileSize = 212;

    private enum IconShape
    {
        FullBleed,
        Mono,
        Multi,
    }

    private static readonly string[] DarkBrands =
    [
        "netflix", "tiktok", "github", "threads", "epic games", "prime video", "apple tv",
        "x (twitter)", "notion calendar", "ubisoft", "obs studio", "cursor", "warp",
    ];

    private static readonly string[] WhiteBrands =
    [
        "youtube", "google", "gmail", "chrome", "notion", "figma", "slack", "zoom", "teams",
        "outlook", "word", "excel", "powerpoint", "onenote",
    ];

    public static BitmapSource Style(BitmapSource source, string? look = null, string? name = null)
    {
        try
        {
            var explicitMode = look?.Trim().ToLowerInvariant() ?? "";
            if (explicitMode == "original")
            {
                return source;
            }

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
            if (!Analyse(pixels, width, height, out var shape, out var brand, out var darkShare, out var lightLogo))
            {
                return source;
            }

            var mode = explicitMode;
            if (mode is "" or "auto")
            {
                mode = BrandLook(name)
                    ?? (shape == IconShape.FullBleed
                        ? "full"
                        : shape == IconShape.Mono
                            ? "brand"
                            : lightLogo
                                ? "dark"
                                : "white");
            }

            if (mode == "brand" && brand == Color.FromRgb(128, 128, 128))
            {
                brand = Dominant(bgra);
            }

            var visual = new DrawingVisual();
            RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
            using (var dc = visual.RenderOpen())
            {
                MacIconStyler.DrawShadow(dc);

                var tile = new Rect(TileLeft, TileTop, TileSize, TileSize);
                var squircle = Squircle(tile);
                squircle.Freeze();

                // Equivalent to the upstream canvas width where the tile is 86% of the canvas.
                var px = TileSize / 0.86;
                var penWidth = Math.Max(1.0, px / 80.0);

                if (mode == "full")
                {
                    var bounds = OpaqueBounds(pixels, width, height);
                    if (bounds.Width > 0 && bounds.Height > 0)
                    {
                        var crop = new CroppedBitmap(bgra, bounds);
                        crop.Freeze();
                        var target = Rect.Inflate(tile, tile.Width * 0.03, tile.Height * 0.03);
                        dc.PushClip(squircle);
                        dc.DrawImage(crop, target);
                        dc.Pop();
                    }
                }
                else if (mode == "brand")
                {
                    dc.DrawGeometry(Gradient(Lighten(brand, 0.18), Darken(brand, 0.12)), null, squircle);
                    if (darkShare > 0.06)
                    {
                        // The logo has dark details (for example Spotify waves): keep the details
                        // over the brand-colour tile instead of drawing a solid silhouette.
                        var knockout = KnockOut(pixels, width, height, brand);
                        knockout.Freeze();
                        var size = tile.Width * 0.74;
                        dc.DrawImage(knockout, CenterRect(tile, size));
                    }
                    else
                    {
                        var white = Silhouette(pixels, width, height, Color.FromArgb(255, 255, 255, 255));
                        white.Freeze();
                        var shadow = Silhouette(pixels, width, height, Color.FromArgb(60, 0, 0, 0));
                        shadow.Freeze();
                        var size = tile.Width * 0.62;
                        var rect = CenterRect(tile, size);
                        dc.DrawImage(shadow, new Rect(rect.X, rect.Y + (px * 0.012), rect.Width, rect.Height));
                        dc.DrawImage(white, rect);
                    }
                }
                else
                {
                    var (top, bottom) = mode == "dark"
                        ? (Color.FromRgb(52, 52, 56), Color.FromRgb(18, 18, 20))
                        : (Colors.White, Color.FromRgb(236, 236, 241));
                    dc.DrawGeometry(Gradient(top, bottom), null, squircle);
                    var size = tile.Width * 0.70;
                    dc.DrawImage(bgra, CenterRect(tile, size));
                }

                // Gloss: soft light on the upper half, clipped to the squircle.
                var glossAlpha = mode == "white" ? 0 : (mode == "dark" ? 26 : 46);
                if (glossAlpha > 0)
                {
                    dc.PushClip(squircle);
                    var gloss = new LinearGradientBrush
                    {
                        StartPoint = new Point(0, 0),
                        EndPoint = new Point(0, 1),
                        GradientStops =
                        {
                            new GradientStop(Color.FromArgb((byte)glossAlpha, 255, 255, 255), 0),
                            new GradientStop(Color.FromArgb(0, 255, 255, 255), 1),
                        },
                    };
                    gloss.Freeze();
                    dc.DrawRectangle(gloss, null, new Rect(tile.X, tile.Y, tile.Width, tile.Height * 0.55));
                    dc.Pop();
                }

                // Crisp rim light on an inner squircle plus the outer hairline edge.
                var inner = Rect.Inflate(tile, -penWidth / 2, -penWidth / 2);
                var rim = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(0, 1),
                    GradientStops =
                    {
                        new GradientStop(Color.FromArgb(120, 255, 255, 255), 0),
                        new GradientStop(Color.FromArgb(10, 255, 255, 255), 1),
                    },
                };
                rim.Freeze();
                var rimPen = new Pen(rim, penWidth);
                rimPen.Freeze();
                dc.DrawGeometry(null, rimPen, Squircle(inner));

                var edgeAlpha = mode == "white" ? 34 : 22;
                var edgePen = new Pen(new SolidColorBrush(Color.FromArgb((byte)edgeAlpha, 0, 0, 0)), penWidth);
                edgePen.Freeze();
                dc.DrawGeometry(null, edgePen, squircle);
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

    private static bool Analyse(
        byte[] px,
        int w,
        int h,
        out IconShape shape,
        out Color brand,
        out float darkShare,
        out bool lightLogo)
    {
        shape = IconShape.Multi;
        brand = Color.FromRgb(128, 128, 128);
        darkShare = 0;
        lightLogo = false;

        var minX = w;
        var minY = h;
        var maxX = -1;
        var maxY = -1;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                if (px[((y * w) + x) * 4 + 3] <= 24)
                {
                    continue;
                }

                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }
        }

        if (maxX < 0)
        {
            return false;
        }

        var bw = maxX - minX + 1;
        var bh = maxY - minY + 1;
        int solid = 0, opaque = 0, saturated = 0, light = 0, dark = 0;
        double lumSum = 0, vSum = 0, vSq = 0, sr = 0, sg = 0, sb = 0;
        var buckets = new int[12];
        for (var y = minY; y <= maxY; y++)
        {
            for (var x = minX; x <= maxX; x++)
            {
                var i = ((y * w) + x) * 4;
                byte a = px[i + 3];
                if (a > 200) solid++;
                if (a < 128) continue;
                opaque++;
                byte b = px[i];
                byte g = px[i + 1];
                byte r = px[i + 2];
                ToHsv(r, g, b, out var hue, out var s, out var v);
                if (s < 0.18 && v > 0.82) light++; // white details a silhouette would erase
                if (v < 0.28) dark++;             // dark details that must stay visible
                lumSum += v;
                if (s > 0.35 && v > 0.25)
                {
                    saturated++;
                    vSum += v;
                    vSq += v * v;
                    buckets[(int)(hue / 30) % 12]++;
                    sr += r;
                    sg += g;
                    sb += b;
                }
            }
        }

        var coverage = solid / (float)(bw * bh);
        darkShare = dark / (float)Math.Max(1, opaque);
        // A pale, colourless logo (ChatGPT style) would vanish on a white tile.
        lightLogo = opaque > 0 && saturated < (opaque * 0.06) && (lumSum / opaque) > 0.88 && light > (opaque * 0.6);
        var span = Math.Max(bw, bh) / (float)w;
        var aspect = bw / (float)bh;
        if (coverage > 0.93f && span > 0.78f && aspect > 0.9f && aspect < 1.11f)
        {
            shape = IconShape.FullBleed;
            return true;
        }

        if (saturated > 0)
        {
            brand = Color.FromRgb(
                (byte)(sr / saturated),
                (byte)(sg / saturated),
                (byte)(sb / saturated));
            var top = 0;
            var second = 0;
            for (var b = 0; b < 12; b++)
            {
                // Neighbouring hue buckets count as the same colour family.
                var fam = buckets[b] + buckets[(b + 1) % 12];
                if (fam > top)
                {
                    second = top;
                    top = fam;
                }
                else if (fam > second)
                {
                    second = fam;
                }
            }

            var satShare = saturated / (float)Math.Max(1, opaque);
            var lightShare = light / (float)Math.Max(1, opaque);
            var mean = vSum / saturated;
            var spread = Math.Sqrt(Math.Max(0, (vSq / saturated) - (mean * mean)));
            if (satShare > 0.55f && top > (saturated * 0.82f) && lightShare < 0.012f && spread < 0.115)
            {
                shape = IconShape.Mono;
            }
        }

        return true;
    }

    private static string? BrandLook(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        var n = name.ToLowerInvariant();
        foreach (var key in DarkBrands)
        {
            if (n.Contains(key, StringComparison.Ordinal))
            {
                return "dark";
            }
        }

        foreach (var key in WhiteBrands)
        {
            if (n.Contains(key, StringComparison.Ordinal))
            {
                return "white";
            }
        }

        return null;
    }

    private static Int32Rect OpaqueBounds(byte[] px, int w, int h)
    {
        var minX = w;
        var minY = h;
        var maxX = 0;
        var maxY = 0;
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                if (px[((y * w) + x) * 4 + 3] > 24)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        if (maxX <= minX)
        {
            return new Int32Rect(0, 0, w, h);
        }

        return new Int32Rect(minX, minY, maxX - minX + 1, maxY - minY + 1);
    }

    private static BitmapSource KnockOut(byte[] sourcePixels, int w, int h, Color brand)
    {
        var px = (byte[])sourcePixels.Clone();
        ToHsv(brand.R, brand.G, brand.B, out var brandHue, out _, out _);
        for (var i = 0; i < px.Length; i += 4)
        {
            if (px[i + 3] == 0)
            {
                continue;
            }

            ToHsv(px[i + 2], px[i + 1], px[i], out var hue, out var s, out var v);
            var dh = Math.Abs(hue - brandHue);
            if (dh > 180)
            {
                dh = 360 - dh;
            }

            if (s > 0.3f && v > 0.25f && dh < 40)
            {
                // Fade by how "brand" the pixel is so the edges stay smooth.
                var k = Math.Min(1f, (s - 0.3f) / 0.25f) * Math.Min(1f, (v - 0.25f) / 0.2f);
                px[i + 3] = (byte)(px[i + 3] * (1 - k));
            }
        }

        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        result.Freeze();
        return result;
    }

    private static BitmapSource Silhouette(byte[] sourcePixels, int w, int h, Color color)
    {
        var px = (byte[])sourcePixels.Clone();
        for (var i = 0; i < px.Length; i += 4)
        {
            px[i] = color.B;
            px[i + 1] = color.G;
            px[i + 2] = color.R;
            px[i + 3] = (byte)(px[i + 3] * color.A / 255);
        }

        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
        result.Freeze();
        return result;
    }

    private static Color Dominant(BitmapSource source)
    {
        var small = new RenderTargetBitmap(24, 24, 96, 96, PixelFormats.Bgra32);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(source, new Rect(0, 0, 24, 24));
        }

        small.Render(visual);
        var px = new byte[24 * 24 * 4];
        small.CopyPixels(px, 24 * 4, 0);
        double r = 0, g = 0, b = 0, wsum = 0;
        for (var y = 0; y < 24; y++)
        {
            for (var x = 0; x < 24; x++)
            {
                var i = ((y * 24) + x) * 4;
                var a = px[i + 3];
                if (a < 128)
                {
                    continue;
                }

                byte bb = px[i];
                byte gg = px[i + 1];
                byte rr = px[i + 2];
                ToHsv(rr, gg, bb, out _, out var sat, out var bri);
                var weight = (a / 255.0) * (0.15 + (sat * sat)) * (bri > 0.15 && bri < 0.95 ? 1 : 0.2);
                r += rr * weight;
                g += gg * weight;
                b += bb * weight;
                wsum += weight;
            }
        }

        if (wsum < 0.001)
        {
            return Color.FromRgb(128, 128, 136);
        }

        return Color.FromRgb((byte)(r / wsum), (byte)(g / wsum), (byte)(b / wsum));
    }

    private static LinearGradientBrush Gradient(Color top, Color bottom)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(top, 0),
                new GradientStop(bottom, 1),
            },
        };
        brush.Freeze();
        return brush;
    }

    private static Rect CenterRect(Rect tile, double side)
        => new(tile.X + ((tile.Width - side) / 2.0), tile.Y + ((tile.Height - side) / 2.0), side, side);

    /// <summary>Continuous-corner rounded square (closer to an iOS/macOS squircle than a plain rounded rect).</summary>
    private static Geometry Squircle(Rect r)
    {
        double w = r.Width;
        double k = 0.26 * w;       // corner extent
        double c = k * 0.55;       // bezier handle
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(r.X + k, r.Y), true, true);
            ctx.LineTo(new Point(r.Right - k, r.Y), true, false);
            ctx.BezierTo(
                new Point(r.Right - k + c, r.Y),
                new Point(r.Right, r.Y + k - c),
                new Point(r.Right, r.Y + k),
                true,
                false);
            ctx.LineTo(new Point(r.Right, r.Bottom - k), true, false);
            ctx.BezierTo(
                new Point(r.Right, r.Bottom - k + c),
                new Point(r.Right - k + c, r.Bottom),
                new Point(r.Right - k, r.Bottom),
                true,
                false);
            ctx.LineTo(new Point(r.X + k, r.Bottom), true, false);
            ctx.BezierTo(
                new Point(r.X + k - c, r.Bottom),
                new Point(r.X, r.Bottom - k + c),
                new Point(r.X, r.Bottom - k),
                true,
                false);
            ctx.LineTo(new Point(r.X, r.Y + k), true, false);
            ctx.BezierTo(
                new Point(r.X, r.Y + k - c),
                new Point(r.X + k - c, r.Y),
                new Point(r.X + k, r.Y),
                true,
                false);
        }

        return geometry;
    }

    private static Color Lighten(Color c, double k)
        => Color.FromArgb(
            c.A,
            (byte)(c.R + ((255 - c.R) * k)),
            (byte)(c.G + ((255 - c.G) * k)),
            (byte)(c.B + ((255 - c.B) * k)));

    private static Color Darken(Color c, double k)
        => Color.FromArgb(
            c.A,
            (byte)(c.R * (1 - k)),
            (byte)(c.G * (1 - k)),
            (byte)(c.B * (1 - k)));

    private static void ToHsv(byte r, byte g, byte b, out double hue, out double saturation, out double value)
    {
        double rd = r / 255.0;
        double gd = g / 255.0;
        double bd = b / 255.0;
        double max = Math.Max(rd, Math.Max(gd, bd));
        double min = Math.Min(rd, Math.Min(gd, bd));
        value = max;
        double delta = max - min;
        saturation = max <= 0 ? 0 : delta / max;
        if (delta <= 0)
        {
            hue = 0;
            return;
        }

        if (max == rd)
        {
            hue = 60 * (((gd - bd) / delta) % 6);
        }
        else if (max == gd)
        {
            hue = 60 * (((bd - rd) / delta) + 2);
        }
        else
        {
            hue = 60 * (((rd - gd) / delta) + 4);
        }

        if (hue < 0)
        {
            hue += 360;
        }

        if (hue >= 360)
        {
            hue -= 360;
        }
    }
}
