using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Harbor.App.Interop;

namespace Harbor.App.Services;

/// <summary>How one desktop item should be drawn by <see cref="Controls.DesktopIconTile"/>.</summary>
internal enum DesktopIconKind
{
    App,
    Folder,
    Image,
    Document,
    Archive,
    RecycleBin,
    ThisPC,
    Fallback,
}

/// <summary>
/// Resolved appearance for one desktop item. Apps and the Recycle Bin carry a real 256px
/// bitmap (the same icon the Dock renders) and images carry a decoded thumbnail; folders,
/// documents, archives and This PC are drawn as original vectors.
/// </summary>
internal sealed record DesktopIconVisual(
    DesktopIconKind Kind,
    ImageSource? Bitmap = null,
    string Label = "",
    string? Failure = null);

/// <summary>
/// Resolves desktop items to real app icons (through the same <see cref="IconService"/> the Dock
/// and Launchpad use) or to the matching macOS-inspired file-system artwork. Never invents an
/// app logo: a failed lookup returns a neutral fallback and is recorded in <see cref="Failures"/>.
/// </summary>
internal sealed class DesktopIconResolver
{
    private const string ThisPcClsid = "20D04FE0-3AEA-1069-A2D8-08002B30309D";
    private const string RecycleBinClsid = "645FF040-5081-101B-9F08-00AA002F954E";

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff",
    };

    private static readonly HashSet<string> ArchiveExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".rar", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".xz", ".cab",
    };

    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".txt", ".md", ".rtf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx",
        ".csv", ".json", ".xml", ".html", ".htm", ".css", ".js", ".ts", ".py", ".cs", ".java",
        ".sql", ".log", ".ini", ".yml", ".yaml",
    };

    private static readonly HashSet<string> AppExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".lnk", ".exe", ".msc", ".bat", ".cmd", ".ps1", ".appref-ms",
    };

    private readonly IconService _icons;
    private readonly Dictionary<string, DesktopIconVisual> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _failures = [];

    public DesktopIconResolver(IconService icons)
    {
        _icons = icons;
    }

    /// <summary>Items that fell back because no real icon/thumbnail could be loaded this session.</summary>
    public IReadOnlyList<string> Failures => _failures;

    public DesktopIconVisual Resolve(string id, string name)
    {
        var trimmedId = (id ?? "").Trim();
        var trimmedName = (name ?? "").Trim();
        var key = trimmedId + "\n" + trimmedName;

        if (ImageExtensions.Contains(Path.GetExtension(trimmedId)))
        {
            try
            {
                key += "\n" + File.GetLastWriteTimeUtc(trimmedId).Ticks;
            }
            catch (Exception)
            {
            }
        }

        if (trimmedId.StartsWith("::", StringComparison.Ordinal)
            && trimmedId.Contains(RecycleBinClsid, StringComparison.OrdinalIgnoreCase))
        {
            key += "\n" + RecycleBinService.HasItems();
        }

        if (_cache.TryGetValue(key, out var cached))
        {
            return cached;
        }

        var visual = Create(trimmedId, trimmedName);
        _cache[key] = visual;
        if (visual.Failure is not null)
        {
            _failures.Add(trimmedName.Length > 0 ? trimmedName : trimmedId);
            Log.Warn($"Desktop icon fallback used for '{trimmedName}' ({trimmedId}): {visual.Failure}");
        }

        return visual;
    }

    private DesktopIconVisual Create(string id, string name)
    {
        if (id.Length == 0)
        {
            return Fallback(name, "the desktop item had no path");
        }

        if (id.StartsWith("::", StringComparison.Ordinal))
        {
            if (id.Contains(RecycleBinClsid, StringComparison.OrdinalIgnoreCase))
            {
                return new DesktopIconVisual(
                    DesktopIconKind.RecycleBin,
                    _icons.GetRecycleBinIcon(RecycleBinService.HasItems(), name));
            }

            if (id.Contains(ThisPcClsid, StringComparison.OrdinalIgnoreCase))
            {
                return new DesktopIconVisual(DesktopIconKind.ThisPC);
            }

            if (_icons.TryResolve(id, 0, null, name, out var shellIcon) && shellIcon is not null)
            {
                return new DesktopIconVisual(DesktopIconKind.App, shellIcon);
            }

            return Fallback(name, "the shell item had no loadable icon");
        }

        if (Directory.Exists(id))
        {
            return new DesktopIconVisual(DesktopIconKind.Folder);
        }

        var extension = Path.GetExtension(id);
        if (ImageExtensions.Contains(extension))
        {
            var thumbnail = LoadThumbnail(id, out var imageError);
            return thumbnail is not null
                ? new DesktopIconVisual(DesktopIconKind.Image, thumbnail)
                : Fallback(name, imageError ?? "the picture could not be decoded");
        }

        if (ArchiveExtensions.Contains(extension))
        {
            var label = TypeLabel(extension, "ARCHIVE");
            return new DesktopIconVisual(DesktopIconKind.Archive, Label: label);
        }

        if (DocumentExtensions.Contains(extension))
        {
            return new DesktopIconVisual(DesktopIconKind.Document, Label: TypeLabel(extension, "FILE"));
        }

        if (AppExtensions.Contains(extension))
        {
            return ResolveApp(id, name);
        }

        if (File.Exists(id))
        {
            return new DesktopIconVisual(DesktopIconKind.Document, Label: TypeLabel(extension, "FILE"));
        }

        return Fallback(name, "the item does not exist on disk anymore");
    }

    private DesktopIconVisual ResolveApp(string id, string name)
    {
        var iconPath = id;
        var iconIndex = 0;
        var targetPath = id;

        if (Path.GetExtension(id).Equals(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            var shortcut = ShortcutResolver.Resolve(id);
            if (shortcut is null)
            {
                return Fallback(name, "the shortcut could not be read");
            }

            targetPath = shortcut.TargetPath;
            iconPath = string.IsNullOrWhiteSpace(shortcut.IconPath) ? targetPath : shortcut.IconPath;
            iconIndex = shortcut.IconIndex;
        }

        // Reuse the Dock/Launchpad pipeline: bundled Big Sur artwork for known apps, otherwise the
        // real shell icon wrapped in the same WhiteSur squircle treatment.
        if (_icons.TryResolve(iconPath, iconIndex, targetPath, name, out var icon) && icon is not null)
        {
            return new DesktopIconVisual(DesktopIconKind.App, icon);
        }

        return Fallback(name, $"no icon could be loaded from '{iconPath}'");
    }

    private static BitmapSource? LoadThumbnail(string path, out string? error)
    {
        error = null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(Path.GetFullPath(path), UriKind.Absolute);
            bitmap.DecodePixelWidth = 256;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();
            if (bitmap.PixelWidth <= 0 || bitmap.PixelHeight <= 0)
            {
                error = "the picture had no pixels";
                return null;
            }

            return bitmap;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    private static string TypeLabel(string extension, string fallback)
    {
        var trimmed = extension.TrimStart('.').ToUpperInvariant();
        if (trimmed.Length == 0)
        {
            return fallback;
        }

        return trimmed.Length <= 4 ? trimmed : trimmed[..4];
    }

    private static DesktopIconVisual Fallback(string name, string reason)
        => new(DesktopIconKind.Fallback, Label: name, Failure: reason);
}
