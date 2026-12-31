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
    private static BitmapSource? _finderIcon;
    private static BitmapSource? _launcherIcon;
    private static BitmapSource? _resourceMonitorIcon;
    private static BitmapSource? _settingsIcon;
    private static BitmapSource? _harborIcon;

    public BitmapSource? Get(string? path, int index = 0, string? look = null, string? name = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var expanded = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        var normalizedLook = NormalizeLook(look);
        var key = expanded + "#" + index.ToString() + "#" + normalizedLook + "#" + (name ?? "");
        if (_cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var icon = Load(expanded, index);
        if (icon is not null && normalizedLook != "original")
        {
            icon = WhiteSurIconRenderer.Style(icon, normalizedLook.Length == 0 ? null : normalizedLook, name);
        }

        _cache[key] = icon;
        return icon;
    }

    private static string NormalizeLook(string? look)
    {
        if (string.IsNullOrWhiteSpace(look))
        {
            return "";
        }

        return look.Trim().ToLowerInvariant() switch
        {
            "white" or "dark" or "brand" or "original" => look.Trim().ToLowerInvariant(),
            _ => "",
        };
    }

    /// <summary>Icon for a shortcut/app entry, falling back to the target executable and a letter tile.</summary>
    public ImageSource Resolve(string? iconPath, int iconIndex, string? targetPath, string fallbackName, string? look = null)
        => TryResolve(iconPath, iconIndex, targetPath, fallbackName, out var icon, look) && icon is not null
            ? icon
            : LetterTile(fallbackName);

    /// <summary>
    /// Same lookup as <see cref="Resolve"/>, but reports whether a real app icon was found instead
    /// of silently substituting a letter tile. Used by the desktop layer so failed items can be
    /// shown with a neutral fallback and reported.
    /// </summary>
    public bool TryResolve(
        string? iconPath,
        int iconIndex,
        string? targetPath,
        string fallbackName,
        out ImageSource? icon,
        string? look = null)
    {
        icon = null;
        var normalizedLook = NormalizeLook(look);
        if (MacIconCatalog.IsFinder(fallbackName, targetPath, iconPath))
        {
            icon = GetFinderIcon();
            return true;
        }

        if (MacIconCatalog.IsRestoreHarbor(fallbackName))
        {
            icon = GetHarborIcon();
            return true;
        }

        if (MacIconCatalog.IsResourceMonitor(fallbackName))
        {
            _resourceMonitorIcon ??= MacIconStyler.CreateResourceMonitorIcon();
            icon = _resourceMonitorIcon;
            return true;
        }

        if (MacIconCatalog.IsSettings(fallbackName, targetPath, iconPath) && normalizedLook != "original")
        {
            _settingsIcon ??= MacIconStyler.CreateSettingsIcon();
            icon = _settingsIcon;
            return true;
        }

        // Automatic (Big Sur) prefers the bundled macOS Big Sur icon pack so well-known apps
        // (Chrome, Brave, Edge, VS Code, Office, etc.) keep their familiar Apple-style artwork.
        // Explicit WhiteSur/dark/brand/original choices still style the real Windows shell icon.
        if (normalizedLook.Length == 0)
        {
            var packIcon = MacIconCatalog.Resolve(fallbackName, targetPath, iconPath);
            if (packIcon is not null)
            {
                icon = packIcon;
                return true;
            }
        }

        // Like upstream Harbor, style apps without a bundled icon using the WhiteSur renderer
        // so everything shares the same squircle/tile look and legal provenance.
        var rendered = Get(iconPath, iconIndex, normalizedLook, fallbackName)
            ?? Get(targetPath, 0, normalizedLook, fallbackName);
        if (rendered is not null)
        {
            icon = rendered;
            return true;
        }

        var macIcon = MacIconCatalog.Resolve(fallbackName, targetPath, iconPath);
        if (macIcon is not null)
        {
            icon = macIcon;
            return true;
        }

        return false;
    }

    /// <summary>macOS-style Finder face used for the Dock's built-in Finder entry.</summary>
    public ImageSource GetFinderIcon()
    {
        _finderIcon ??= CreateFinderIcon();
        return _finderIcon;
    }

    /// <summary>macOS-style Launchpad tile grid used for the Dock's built-in Launcher entry.</summary>
    public ImageSource GetLauncherIcon()
    {
        _launcherIcon ??= CreateLauncherIcon();
        return _launcherIcon;
    }

    /// <summary>Harbor's own orb icon, used for Harbor's recovery shortcut instead of the PowerShell icon.</summary>
    public ImageSource GetHarborIcon()
    {
        if (_harborIcon is null)
        {
            var exePath = Environment.ProcessPath;
            _harborIcon = (exePath is not null ? Get(exePath, 0, null, "Harbor") : null) ?? LetterTile("Harbor");
        }

        return _harborIcon;
    }

    /// <summary>macOS-style Trash icon (empty or full) at 256 px.</summary>
    public ImageSource GetRecycleBinIcon(bool full, string fallbackName)
    {
        var key = full ? "recycle:full" : "recycle:empty";
        if (_cache.TryGetValue(key, out var cached) && cached is not null)
        {
            return cached;
        }

        var icon = MacIconStyler.CreateTrashIcon(full);
        _cache[key] = icon;
        return icon;
    }

    private static BitmapSource? Load(string path, int index)
    {
        if (ShellAppsNative.IsShellAppsPath(path))
        {
            return ShellAppsNative.LoadImage(path);
        }

        var isFile = File.Exists(path);
        var isDirectory = !isFile && Directory.Exists(path);
        if (!isFile && !isDirectory)
        {
            return null;
        }

        if (isFile)
        {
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

    private static BitmapSource CreateFinderIcon()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(MacIconStyler.ContentTransform);
            var bounds = new Rect(8, 8, 240, 240);
            var background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0.35, 1),
                GradientStops =
                {
                    new GradientStop(Color.FromRgb(0x35, 0xC8, 0xFF), 0),
                    new GradientStop(Color.FromRgb(0x0B, 0x7B, 0xF2), 0.55),
                    new GradientStop(Color.FromRgb(0x08, 0x58, 0xD8), 1),
                },
            };
            background.Freeze();
            dc.DrawRoundedRectangle(background, null, bounds, 56, 56);

            var gloss = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0x4D, 0xFF, 0xFF, 0xFF), 0),
                    new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.55),
                },
            };
            gloss.Freeze();
            dc.DrawRoundedRectangle(gloss, null, bounds, 56, 56);

            var plate = new StreamGeometry();
            using (var g = plate.Open())
            {
                g.BeginFigure(new Point(108, 34), true, true);
                g.BezierTo(new Point(150, 10), new Point(208, 16), new Point(230, 54), true, false);
                g.LineTo(new Point(230, 226), true, false);
                g.BezierTo(new Point(214, 240), new Point(190, 244), new Point(165, 244), true, false);
                g.LineTo(new Point(88, 244), true, false);
                g.BezierTo(new Point(112, 208), new Point(128, 166), new Point(126, 130), true, false);
                g.BezierTo(new Point(124, 90), new Point(98, 64), new Point(108, 34), true, false);
            }

            plate.Freeze();
            var plateBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0.2, 1),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0xFA, 0xF8, 0xFD, 0xFF), 0),
                    new GradientStop(Color.FromArgb(0xF2, 0xD8, 0xEE, 0xFF), 1),
                },
            };
            plateBrush.Freeze();
            dc.DrawGeometry(plateBrush, null, plate);

            var ink = new SolidColorBrush(Color.FromRgb(0x0A, 0x3D, 0x9C));
            ink.Freeze();
            dc.DrawEllipse(ink, null, new Point(86, 106), 9, 14);
            dc.DrawEllipse(ink, null, new Point(160, 106), 9, 14);

            var smile = new StreamGeometry();
            using (var g = smile.Open())
            {
                g.BeginFigure(new Point(68, 160), false, false);
                g.BezierTo(new Point(98, 194), new Point(158, 196), new Point(190, 158), true, false);
            }

            smile.Freeze();
            var smilePen = new Pen(ink, 11)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round,
                LineJoin = PenLineJoin.Round,
            };
            smilePen.Freeze();
            dc.DrawGeometry(null, smilePen, smile);
            dc.Pop();
        }

        return Render(visual);
    }

    private static BitmapSource CreateLauncherIcon()
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(MacIconStyler.ContentTransform);
            var bounds = new Rect(8, 8, 240, 240);
            var background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
                GradientStops =
                {
                    new GradientStop(Color.FromRgb(0xFC, 0xFD, 0xFF), 0),
                    new GradientStop(Color.FromRgb(0xDD, 0xE2, 0xEA), 1),
                },
            };
            background.Freeze();
            var border = new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0x00, 0x00, 0x00)), 2);
            border.Freeze();
            dc.DrawRoundedRectangle(background, border, bounds, 56, 56);

            var colors = new[]
            {
                Color.FromRgb(0xFF, 0x5E, 0x57), Color.FromRgb(0xFF, 0xA6, 0x2E), Color.FromRgb(0xFF, 0xD6, 0x0A),
                Color.FromRgb(0x34, 0xC7, 0x59), Color.FromRgb(0x32, 0xAD, 0xE6), Color.FromRgb(0x0A, 0x84, 0xFF),
                Color.FromRgb(0xAF, 0x52, 0xDE), Color.FromRgb(0xFF, 0x37, 0x92), Color.FromRgb(0x58, 0x56, 0xD6),
            };

            const double cell = 38;
            const double gap = 27;
            const double start = (256 - (cell * 3 + gap * 2)) / 2.0;
            for (var i = 0; i < colors.Length; i++)
            {
                var brush = new SolidColorBrush(colors[i]);
                brush.Freeze();
                var x = start + (i % 3) * (cell + gap);
                var y = start + (i / 3) * (cell + gap);
                dc.DrawRoundedRectangle(brush, null, new Rect(x, y, cell, cell), 10, 10);
            }

            dc.Pop();
        }

        return Render(visual);
    }

    private static BitmapSource Render(DrawingVisual visual)
    {
        var bitmap = new RenderTargetBitmap(256, 256, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Big Sur-style tinted letter tile for apps whose icon cannot be extracted.</summary>
    public static BitmapSource LetterTile(string name) => MacIconStyler.CreateLetterTile(name);
}
