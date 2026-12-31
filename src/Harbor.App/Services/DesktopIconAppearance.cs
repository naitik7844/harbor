using System.IO;
using System.Windows.Media;

namespace Harbor.App.Services;

/// <summary>Original, simple line glyphs drawn on the macOS-inspired desktop tiles.</summary>
internal enum DesktopGlyph
{
    App,
    Code,
    Compass,
    Globe,
    Shield,
    Terminal,
    Play,
    Archive,
    Branch,
    Refresh,
    Speaker,
    Phone,
    Sparkle,
    Folder,
    Image,
    Document,
    Text,
    Database,
    Computer,
    Trash,
    Gear,
}

/// <summary>One tile's vertical gradient and centered glyph.</summary>
internal readonly record struct DesktopIconStyle(DesktopGlyph Glyph, Color Top, Color Bottom);

/// <summary>
/// Chooses an original macOS-inspired tile appearance for every desktop item: a distinct vertical
/// gradient per known app (and a deterministic hue for unknown shortcuts) plus a simple glyph for
/// apps, folders, images, documents and system locations. None of these are copied from Apple.
/// </summary>
internal static class DesktopIconAppearance
{
    private static readonly Color FolderTop = Rgb(0x7D, 0xD3, 0xFC);
    private static readonly Color FolderBottom = Rgb(0x25, 0x63, 0xEB);

    public static DesktopIconStyle For(string id, string name)
    {
        var trimmedName = (name ?? "").Trim();
        var lowerName = trimmedName.ToLowerInvariant();
        var trimmedId = (id ?? "").Trim();

        if (trimmedId.StartsWith("::", StringComparison.Ordinal))
        {
            return ForShellItem(trimmedId, lowerName);
        }

        if (trimmedId.Length > 0 && Directory.Exists(trimmedId))
        {
            return new DesktopIconStyle(DesktopGlyph.Folder, FolderTop, FolderBottom);
        }

        var known = ForKnownApp(lowerName);
        if (known is not null)
        {
            return known.Value;
        }

        var extension = trimmedId.Length > 0 ? Path.GetExtension(trimmedId).ToLowerInvariant() : "";
        switch (extension)
        {
            case ".jpg":
            case ".jpeg":
            case ".png":
            case ".gif":
            case ".webp":
            case ".bmp":
            case ".svg":
                return new DesktopIconStyle(DesktopGlyph.Image, Rgb(0xFF, 0x9A, 0xC4), Rgb(0xDB, 0x27, 0x77));
            case ".pdf":
                return new DesktopIconStyle(DesktopGlyph.Document, Rgb(0xFF, 0x8A, 0x8A), Rgb(0xC8, 0x1E, 0x1E));
            case ".txt":
            case ".md":
            case ".rtf":
                return new DesktopIconStyle(DesktopGlyph.Text, Rgb(0xF7, 0xC9, 0x65), Rgb(0xD9, 0x77, 0x06));
            case ".doc":
            case ".docx":
                return new DesktopIconStyle(DesktopGlyph.Document, Rgb(0x60, 0xB5, 0xFF), Rgb(0x1D, 0x4E, 0xD8));
            case ".zip":
            case ".rar":
            case ".7z":
            case ".tar":
            case ".gz":
                return new DesktopIconStyle(DesktopGlyph.Archive, Rgb(0xB8, 0x96, 0xFF), Rgb(0x6D, 0x28, 0xD9));
            case ".sql":
            case ".db":
            case ".sqlite":
                return new DesktopIconStyle(DesktopGlyph.Database, Rgb(0x4A, 0xDE, 0x9B), Rgb(0x05, 0x96, 0x69));
            case ".html":
            case ".htm":
                return new DesktopIconStyle(DesktopGlyph.Code, Rgb(0xFF, 0xA4, 0x5C), Rgb(0xEA, 0x58, 0x0C));
            case ".mp3":
            case ".wav":
            case ".flac":
                return new DesktopIconStyle(DesktopGlyph.Speaker, Rgb(0xFF, 0x8C, 0xB4), Rgb(0xBE, 0x18, 0x5D));
            case ".mp4":
            case ".mov":
            case ".mkv":
                return new DesktopIconStyle(DesktopGlyph.Play, Rgb(0xFF, 0x9F, 0x6A), Rgb(0xDC, 0x26, 0x26));
            case ".exe":
            case ".lnk":
            case ".bat":
            case ".cmd":
                return DeterministicApp(lowerName, trimmedId.Length > 0 ? trimmedId : trimmedName);
            default:
                if (extension.Length > 0)
                {
                    return new DesktopIconStyle(DesktopGlyph.Document, Rgb(0xA8, 0xBA, 0xD8), Rgb(0x47, 0x55, 0x69));
                }

                return new DesktopIconStyle(DesktopGlyph.Document, Rgb(0xA8, 0xBA, 0xD8), Rgb(0x47, 0x55, 0x69));
        }
    }

    private static DesktopIconStyle ForShellItem(string id, string lowerName)
    {
        if (id.Contains("20D04FE0-3AEA-1069-A2D8-08002B30309D", StringComparison.OrdinalIgnoreCase))
        {
            return new DesktopIconStyle(DesktopGlyph.Computer, Rgb(0x7E, 0xB2, 0xFF), Rgb(0x2D, 0x5B, 0xD7));
        }

        if (id.Contains("645FF040-5081-101B-9F08-00AA002F954E", StringComparison.OrdinalIgnoreCase))
        {
            return new DesktopIconStyle(DesktopGlyph.Trash, Rgb(0x9B, 0xAC, 0xBE), Rgb(0x47, 0x59, 0x6C));
        }

        if (id.Contains("26EE0668-A00A-44D7-9371-BEB064C98683", StringComparison.OrdinalIgnoreCase))
        {
            return new DesktopIconStyle(DesktopGlyph.Gear, Rgb(0x9B, 0xA5, 0xB4), Rgb(0x4B, 0x55, 0x63));
        }

        return DeterministicApp(lowerName, id);
    }

    private static DesktopIconStyle? ForKnownApp(string lowerName)
    {
        if (lowerName.Length == 0)
        {
            return null;
        }

        if (Contains(lowerName, "visual studio code", "vs code"))
        {
            return Style(DesktopGlyph.Code, 0x38, 0xA8, 0xFF, 0x14, 0x64, 0xD8);
        }

        if (Contains(lowerName, "antigravity"))
        {
            return Style(DesktopGlyph.Code, 0x9D, 0x7C, 0xFF, 0x58, 0x36, 0xD6);
        }

        if (Contains(lowerName, "opencode"))
        {
            return Style(DesktopGlyph.Code, 0x5C, 0x68, 0x78, 0x1B, 0x21, 0x2A);
        }

        if (Contains(lowerName, "comet"))
        {
            return Style(DesktopGlyph.Sparkle, 0xFF, 0xA1, 0x62, 0xE5, 0x48, 0x1F);
        }

        if (Contains(lowerName, "google chrome", "chrome"))
        {
            return Style(DesktopGlyph.Globe, 0x53, 0xB1, 0xFF, 0x19, 0x63, 0xD2);
        }

        if (Contains(lowerName, "brave"))
        {
            return Style(DesktopGlyph.Shield, 0xFF, 0x90, 0x52, 0xD9, 0x48, 0x1F);
        }

        if (Contains(lowerName, "microsoft edge", "edge"))
        {
            return Style(DesktopGlyph.Compass, 0x2C, 0xCA, 0xDA, 0x0B, 0x7A, 0xA3);
        }

        if (Contains(lowerName, "firefox"))
        {
            return Style(DesktopGlyph.Globe, 0xFF, 0x92, 0x3E, 0xD9, 0x4A, 0x0F);
        }

        if (Contains(lowerName, "git bash"))
        {
            return Style(DesktopGlyph.Terminal, 0xFF, 0x8A, 0x3D, 0xC2, 0x41, 0x0C);
        }

        if (Contains(lowerName, "github desktop"))
        {
            return Style(DesktopGlyph.Branch, 0x69, 0x75, 0x83, 0x24, 0x29, 0x2F);
        }

        if (Contains(lowerName, "vlc"))
        {
            return Style(DesktopGlyph.Play, 0xFF, 0xB3, 0x24, 0xE0, 0x6A, 0x00);
        }

        if (Contains(lowerName, "winrar"))
        {
            return Style(DesktopGlyph.Archive, 0x8F, 0x6B, 0xF5, 0x4C, 0x1D, 0x95);
        }

        if (Contains(lowerName, "recoverit"))
        {
            return Style(DesktopGlyph.Refresh, 0x2D, 0xD4, 0xBF, 0x0F, 0x76, 0x6E);
        }

        if (Contains(lowerName, "zebronics"))
        {
            return Style(DesktopGlyph.Speaker, 0xFB, 0x71, 0x85, 0xBE, 0x12, 0x3C);
        }

        if (Contains(lowerName, "vivo office", "vivo"))
        {
            return Style(DesktopGlyph.Phone, 0x60, 0xA5, 0xFA, 0x1D, 0x4E, 0xD8);
        }

        if (Contains(lowerName, "word"))
        {
            return Style(DesktopGlyph.Document, 0x4F, 0x9B, 0xFF, 0x1D, 0x4E, 0xD8);
        }

        if (Contains(lowerName, "excel"))
        {
            return Style(DesktopGlyph.Database, 0x34, 0xD3, 0x99, 0x04, 0x78, 0x57);
        }

        if (Contains(lowerName, "powerpoint"))
        {
            return Style(DesktopGlyph.Document, 0xFF, 0x85, 0x6A, 0xC2, 0x41, 0x0C);
        }

        if (Contains(lowerName, "onenote"))
        {
            return Style(DesktopGlyph.Document, 0xB7, 0x8B, 0xFF, 0x6D, 0x28, 0xD9);
        }

        if (Contains(lowerName, "onedrive"))
        {
            return Style(DesktopGlyph.Globe, 0x48, 0xB8, 0xFF, 0x12, 0x6F, 0xD6);
        }

        if (Contains(lowerName, "docker"))
        {
            return Style(DesktopGlyph.App, 0x43, 0xBA, 0xFF, 0x0B, 0x5F, 0xBD);
        }

        if (Contains(lowerName, "python"))
        {
            return Style(DesktopGlyph.Terminal, 0xFF, 0xD4, 0x3B, 0x2B, 0x6C, 0xB0);
        }

        if (Contains(lowerName, "figma"))
        {
            return Style(DesktopGlyph.Sparkle, 0xFF, 0x7A, 0x7A, 0x7C, 0x3A, 0xED);
        }

        if (Contains(lowerName, "slack"))
        {
            return Style(DesktopGlyph.Sparkle, 0xC0, 0x7B, 0xFF, 0x61, 0x1F, 0x8A);
        }

        if (Contains(lowerName, "steam"))
        {
            return Style(DesktopGlyph.Play, 0x4D, 0xA6, 0xFF, 0x0B, 0x35, 0x71);
        }

        if (Contains(lowerName, "wechat"))
        {
            return Style(DesktopGlyph.Sparkle, 0x5A, 0xE0, 0x7E, 0x0F, 0x8F, 0x4A);
        }

        if (Contains(lowerName, "android studio"))
        {
            return Style(DesktopGlyph.Code, 0x5C, 0xD6, 0x8A, 0x0C, 0x7A, 0x54);
        }

        if (Contains(lowerName, "tor browser"))
        {
            return Style(DesktopGlyph.Globe, 0xB2, 0x88, 0xF5, 0x4C, 0x1D, 0x95);
        }

        if (Contains(lowerName, "remote desktop"))
        {
            return Style(DesktopGlyph.Computer, 0x65, 0xCB, 0xF5, 0x0B, 0x6E, 0x99);
        }

        if (Contains(lowerName, "settings", "control panel"))
        {
            return Style(DesktopGlyph.Gear, 0xA6, 0xAE, 0xBC, 0x4B, 0x55, 0x63);
        }

        return null;
    }

    private static DesktopIconStyle DeterministicApp(string lowerName, string key)
    {
        var hue = StableHash(key.Length > 0 ? key : lowerName) % 360;
        var top = ColorFromHsl(hue, 0.62, 0.64);
        var bottom = ColorFromHsl((hue + 12) % 360, 0.66, 0.42);
        return new DesktopIconStyle(DesktopGlyph.App, top, bottom);
    }

    private static DesktopIconStyle Style(DesktopGlyph glyph, byte r1, byte g1, byte b1, byte r2, byte g2, byte b2)
        => new(glyph, Rgb(r1, g1, b1), Rgb(r2, g2, b2));

    private static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

    private static bool Contains(string value, params string[] fragments)
    {
        foreach (var fragment in fragments)
        {
            if (value.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static uint StableHash(string value)
    {
        unchecked
        {
            var hash = 2166136261u;
            foreach (var ch in value)
            {
                hash ^= ch;
                hash *= 16777619u;
            }

            return hash;
        }
    }

    private static Color ColorFromHsl(double h, double s, double l)
    {
        h = (h % 360 + 360) % 360;
        var c = (1 - Math.Abs((2 * l) - 1)) * s;
        var x = c * (1 - Math.Abs(((h / 60) % 2) - 1));
        var m = l - (c / 2);
        double r, g, b;
        if (h < 60)
        {
            (r, g, b) = (c, x, 0);
        }
        else if (h < 120)
        {
            (r, g, b) = (x, c, 0);
        }
        else if (h < 180)
        {
            (r, g, b) = (0, c, x);
        }
        else if (h < 240)
        {
            (r, g, b) = (0, x, c);
        }
        else if (h < 300)
        {
            (r, g, b) = (x, 0, c);
        }
        else
        {
            (r, g, b) = (c, 0, x);
        }

        return Color.FromRgb(
            (byte)Math.Round((r + m) * 255),
            (byte)Math.Round((g + m) * 255),
            (byte)Math.Round((b + m) * 255));
    }
}
