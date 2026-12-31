using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Harbor.App.Services;

/// <summary>
/// Maps installed Windows apps onto bundled macOS Big Sur-style icon assets.
/// Icons that are not in the pack are handled by <see cref="MacIconStyler"/>.
/// </summary>
internal static class MacIconCatalog
{
    private static readonly Dictionary<string, string> ByExecutable = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome.exe"] = "Chrome.png",
        ["brave.exe"] = "Brave.png",
        ["code.exe"] = "VSCode.png",
        ["studio64.exe"] = "AndroidStudio.png",
        ["githubdesktop.exe"] = "GitHub.png",
        ["excel.exe"] = "Excel.png",
        ["winword.exe"] = "Word.png",
        ["powerpnt.exe"] = "PowerPoint.png",
        ["onedrive.exe"] = "OneDrive.png",
        ["vlc.exe"] = "VLC.png",
        ["mstsc.exe"] = "RemoteDesktop.png",
        ["docker.exe"] = "Docker.png",
        ["figma.exe"] = "Figma.png",
        ["steam.exe"] = "Steam.png",
        ["wechat.exe"] = "WeChat.png",
        ["tor.exe"] = "TorBrowser.png",
        ["slack.exe"] = "Slack.png",
        ["python.exe"] = "Python.png",
        ["pythonw.exe"] = "Python.png",
        ["git-bash.exe"] = "GitBash.png",
        ["git-cmd.exe"] = "GitCmd.png",
        ["git-gui.exe"] = "GitGui.png",
    };

    // Ordered: the first matching fragment wins (for example "idle" must be checked
    // before the generic "python" entry).
    private static readonly (string Fragment, string Asset)[] ByName =
    [
        ("idle", "PythonIdle.png"),
        ("module docs", "PythonDocs.png"),
        ("python", "Python.png"),
        ("git bash", "GitBash.png"),
        ("git cmd", "GitCmd.png"),
        ("git gui", "GitGui.png"),
        ("install additional tools for node.js", "NodeInstallTools.png"),
        ("node.js command prompt", "NodeCmdPrompt.png"),
        ("amd bug report", "AmdBugReport.png"),
        ("visual studio code", "VSCode.png"),
        // Edge's bundled asset carries an old "E" badge; WhiteSur's modern swirl on a clean
        // tile matches the current macOS Edge icon much better.
        ("google chrome", "Chrome.png"),
        ("brave", "Brave.png"),
        ("android studio", "AndroidStudio.png"),
        ("github desktop", "GitHub.png"),
        ("powerpoint", "PowerPoint.png"),
        ("excel", "Excel.png"),
        ("onenote", "OneNote.png"),
        ("word", "Word.png"),
        ("onedrive", "OneDrive.png"),
        ("vlc", "VLC.png"),
        ("remote desktop", "RemoteDesktop.png"),
        ("docker", "Docker.png"),
        ("figma", "Figma.png"),
        ("steam", "Steam.png"),
        ("wechat", "WeChat.png"),
        ("tor browser", "TorBrowser.png"),
        ("slack", "Slack.png"),
    ];

    private static readonly Dictionary<string, BitmapSource?> AssetCache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? Resolve(string? name, string? targetPath, string? iconPath)
    {
        var asset = FindAsset(name, targetPath, iconPath);
        return asset is null ? null : LoadAsset(asset);
    }

    public static bool IsRestoreHarbor(string? name)
        => !string.IsNullOrWhiteSpace(name)
           && name.Trim().Equals("Restore Harbor", StringComparison.OrdinalIgnoreCase);

    public static bool IsResourceMonitor(string? name)
        => !string.IsNullOrWhiteSpace(name)
           && name.Trim().Equals("Resource Monitor", StringComparison.OrdinalIgnoreCase);

    public static bool IsSettings(string? name, string? targetPath, string? iconPath)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            var trimmed = name.Trim();
            if (trimmed.Equals("Settings", StringComparison.OrdinalIgnoreCase)
                || trimmed.Equals("System Settings", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return FileNameEquals(targetPath, "SystemSettings.exe")
               || FileNameEquals(iconPath, "SystemSettings.exe")
               || (targetPath?.Trim().StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase) ?? false);
    }

    public static bool IsFinder(string? name, string? targetPath, string? iconPath)
    {
        if (!string.IsNullOrWhiteSpace(name)
            && (name.Equals("File Explorer", StringComparison.OrdinalIgnoreCase)
                || name.Equals("Finder", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        return FileNameEquals(targetPath, "explorer.exe") || FileNameEquals(iconPath, "explorer.exe");
    }

    private static string? FindAsset(string? name, string? targetPath, string? iconPath)
    {
        if (!string.IsNullOrWhiteSpace(name))
        {
            var normalizedName = name.Trim().ToLowerInvariant();
            foreach (var (fragment, asset) in ByName)
            {
                if (ContainsTerm(normalizedName, fragment))
                {
                    return asset;
                }
            }
        }

        if (ByExecutable.TryGetValue(GetFileName(targetPath), out var byTarget))
        {
            return byTarget;
        }

        if (ByExecutable.TryGetValue(GetFileName(iconPath), out var byIcon))
        {
            return byIcon;
        }

        return null;
    }

    private static bool ContainsTerm(string name, string term)
    {
        var index = name.IndexOf(term, StringComparison.Ordinal);
        while (index >= 0)
        {
            // Require a word boundary before the term so "MySQL Shell" does not match "SQL Shell".
            if (index == 0 || !char.IsLetterOrDigit(name[index - 1]))
            {
                return true;
            }

            index = name.IndexOf(term, index + 1, StringComparison.Ordinal);
        }

        return false;
    }

    private static string GetFileName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        try
        {
            return Path.GetFileName(path.Trim().Trim('"'));
        }
        catch (ArgumentException)
        {
            return string.Empty;
        }
    }

    private static bool FileNameEquals(string? path, string fileName)
        => GetFileName(path).Equals(fileName, StringComparison.OrdinalIgnoreCase);

    private static BitmapSource? LoadAsset(string asset)
    {
        if (AssetCache.TryGetValue(asset, out var cached))
        {
            return cached;
        }

        BitmapSource? image = null;
        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(
                "pack://application:,,,/Harbor;component/Assets/MacIcons/" + asset,
                UriKind.Absolute);
            bitmap.DecodePixelWidth = 256;
            bitmap.DecodePixelHeight = 256;
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();
            image = bitmap;
        }
        catch (Exception)
        {
        }

        AssetCache[asset] = image;
        return image;
    }
}
