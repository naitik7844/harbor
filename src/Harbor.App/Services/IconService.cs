using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Harbor.App.Interop;

namespace Harbor.App.Services;

/// <summary>Loads and caches shell icons as frozen WPF bitmaps.</summary>
public sealed class IconService
{
    private readonly Dictionary<string, BitmapSource?> _cache = new(StringComparer.OrdinalIgnoreCase);

    public BitmapSource? Get(string? path, int index = 0)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var expanded = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        var key = expanded + "#" + index.ToString();
        if (_cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var icon = Load(expanded, index);
        _cache[key] = icon;
        return icon;
    }

    /// <summary>Icon for a shortcut/app entry, falling back to the target executable and a letter tile.</summary>
    public ImageSource Resolve(string? iconPath, int iconIndex, string? targetPath, string fallbackName)
    {
        return (ImageSource?)Get(iconPath, iconIndex)
            ?? Get(targetPath)
            ?? LetterTile(fallbackName);
    }

    /// <summary>
    /// Windows' own Recycle Bin icon (empty or full) at 256 px, falling back to a letter tile
    /// if the shell cannot provide it.
    /// </summary>
    public ImageSource GetRecycleBinIcon(bool full, string fallbackName)
    {
        var key = full ? "recycle:full" : "recycle:empty";
        if (_cache.TryGetValue(key, out var cached) && cached is not null)
        {
            return cached;
        }

        BitmapSource? icon = null;
        var hicon = StockIconNative.GetRecycleBinIcon(full);
        if (hicon != nint.Zero)
        {
            try
            {
                icon = Convert(hicon);
            }
            finally
            {
                NativeMethods.DestroyIcon(hicon);
            }
        }

        icon ??= LetterTile(fallbackName);
        _cache[key] = icon;
        return icon;
    }

    private static BitmapSource? Load(string path, int index)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var hicons = new nint[1];
            var ids = new uint[1];
            var count = NativeMethods.PrivateExtractIcons(path, index, 256, 256, hicons, ids, 1, 0);
            if (count > 0 && hicons[0] != 0)
            {
                try
                {
                    return Convert(hicons[0]);
                }
                finally
                {
                    NativeMethods.DestroyIcon(hicons[0]);
                }
            }
        }
        catch (Exception)
        {
        }

        try
        {
            var info = new SHFILEINFO();
            var result = NativeMethods.SHGetFileInfo(
                path,
                NativeMethods.FILE_ATTRIBUTE_NORMAL,
                ref info,
                (uint)Marshal.SizeOf<SHFILEINFO>(),
                NativeMethods.SHGFI_ICON | NativeMethods.SHGFI_LARGEICON);
            if (result != 0 && info.hIcon != 0)
            {
                try
                {
                    return Convert(info.hIcon);
                }
                finally
                {
                    NativeMethods.DestroyIcon(info.hIcon);
                }
            }
        }
        catch (Exception)
        {
        }

        return null;
    }

    private static BitmapSource Convert(nint hicon)
    {
        var source = Imaging.CreateBitmapSourceFromHIcon(hicon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        source.Freeze();
        return source;
    }

    /// <summary>Simple letter tile for apps whose icon cannot be extracted.</summary>
    public static BitmapSource LetterTile(string name)
    {
        var size = 128;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var hue = Math.Abs(name.GetHashCode(StringComparison.OrdinalIgnoreCase)) % 360;
            var color = ColorFromHsl(hue, 0.45, 0.45);
            dc.DrawRoundedRectangle(
                new SolidColorBrush(color),
                null,
                new Rect(0, 0, size, size),
                size * 0.22,
                size * 0.22);

            var text = string.IsNullOrWhiteSpace(name) ? "?" : name.Trim()[..1].ToUpperInvariant();
            var formatted = new FormattedText(
                text,
                System.Globalization.CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI Variable Display, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                size * 0.52,
                Brushes.White,
                1.0);
            dc.DrawText(formatted, new Point((size - formatted.Width) / 2, (size - formatted.Height) / 2));
        }

        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static Color ColorFromHsl(double h, double s, double l)
    {
        var c = (1 - Math.Abs(2 * l - 1)) * s;
        var x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
        var m = l - c / 2;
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
