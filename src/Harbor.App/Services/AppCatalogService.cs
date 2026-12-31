using System.IO;
using Harbor.App.Interop;
using Harbor.Core;

namespace Harbor.App.Services;

/// <summary>
/// Discovers user-facing apps from classic Start-menu shortcuts and the shell's
/// <c>shell:AppsFolder</c>, which also contains packaged Store/MSIX apps.
/// </summary>
public sealed class AppCatalogService
{
    private static readonly string[] SkippedNameFragments =
    [
        "uninstall",
        "readme",
        "read me",
        "release notes",
        "documentation",
        "docs",
        "manual",
        "manuals",
        "website",
        "homepage",
        "support",
        "feedback",
        "getting started",
        "what's new",
        "what is new",
        "license",
        "licence",
        "help",
        "faq",
        "reset preferences",
        "reset cache",
        "installation notes",
        "reload configuration",
        "send to ",
        "restore harbor",
        "install additional tools",
        "installer",
        "stack builder",
        "skinned",
        "htdocs folder",
    ];

    // Short or generic names that should be filtered as whole entries instead of substrings
    // (a plain "run" or "help" substring would swallow real app names).
    private static readonly HashSet<string> SkippedExactNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "run",
        "control panel",
        "windows tools",
        "administrative tools",
        "component services",
        "computer management",
        "defragment and optimize drives",
        "disk cleanup",
        "event viewer",
        "iscsi initiator",
        "memory diagnostics tool",
        "windows memory diagnostic",
        "odbc data sources (32-bit)",
        "odbc data sources (64-bit)",
        "performance monitor",
        "recovery drive",
        "registry editor",
        "resource monitor",
        "services",
        "steps recorder",
        "character map",
        "system configuration",
        "system information",
        "task scheduler",
        "windows defender firewall with advanced security",
        "live captions",
        "magnifier",
        "narrator",
        "on-screen keyboard",
        "voice access",
        "voiceaccess",
        "click to do",
        "copilot",
        "feedback hub",
        "get help",
        "get started",
        "tips",
        "family",
        "bing wallpaper",
        "quick assist",
        "game bar",
        "windows backup",
        "windows powershell",
        "windows powershell (x86)",
        "windows powershell ise 5.1",
        "windows powershell ise 5.1 (x86)",
    };

    // Start-menu folders whose contents are maintenance scripts, help pages, accessibility
    // utilities or duplicate shell tools rather than normal launcher apps.
    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Startup",
        "Administrative Tools",
        "Accessories",
        "Windows PowerShell",
        "Accessibility",
    };

    private static readonly HashSet<string> DocumentExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".url",
        ".html",
        ".htm",
        ".txt",
        ".chm",
        ".pdf",
        ".md",
        ".rtf",
    };

    private static readonly string[] PreferredPins =
    [
        // File Explorer is represented by the Dock's built-in Finder at the left end, so it is
        // intentionally not stored as a pinned app.
        "Microsoft Edge",
        "Google Chrome",
        "Windows Terminal",
        "Terminal",
        "Notepad",
        "Settings",
        "Calculator",
        "Paint",
        "Snipping Tool",
    ];

    private readonly List<AppEntry> _entries = [];

    public IReadOnlyList<AppEntry> Entries => _entries;

    /// <summary>Incremented whenever the app catalogue is rescanned.</summary>
    public int Version { get; private set; }

    public void Load()
    {
        _entries.Clear();

        var windowsDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var explorer = Path.Combine(windowsDirectory, "explorer.exe");
        var notepad = Path.Combine(windowsDirectory, "System32", "notepad.exe");
        var settingsExe = Path.Combine(windowsDirectory, "ImmersiveControlPanel", "SystemSettings.exe");

        AddBuiltIn(new AppEntry
        {
            Id = "builtin:explorer",
            Name = "File Explorer",
            TargetPath = explorer,
            IconPath = explorer,
        });

        AddBuiltIn(new AppEntry
        {
            Id = "builtin:notepad",
            Name = "Notepad",
            TargetPath = notepad,
            IconPath = notepad,
        });

        AddBuiltIn(new AppEntry
        {
            Id = "builtin:settings",
            Name = "Settings",
            TargetPath = "ms-settings:",
            IconPath = File.Exists(settingsExe) ? settingsExe : "shell32.dll",
            IconIndex = File.Exists(settingsExe) ? 0 : 316,
        });

        var seenNames = new HashSet<string>(_entries.Select(e => e.Name), StringComparer.OrdinalIgnoreCase);
        var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        LoadStartMenuShortcuts(seenNames, seenTargets);
        LoadShellAppsFolder(seenNames, seenTargets);

        _entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        Version++;
        Log.Info($"App catalogue loaded with {_entries.Count} entries.");
    }

    private void LoadStartMenuShortcuts(HashSet<string> seenNames, HashSet<string> seenTargets)
    {
        var directories = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms),
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
        };

        foreach (var directory in directories)
        {
            if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
            {
                continue;
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(directory, "*.lnk", SearchOption.AllDirectories)
                    .OrderBy(f => f, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                Log.Warn($"Could not scan Start menu folder '{directory}'", ex);
                continue;
            }

            foreach (var file in files)
            {
                var relative = Path.GetRelativePath(directory, file);
                var segments = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (segments.Any(segment => SkippedFolders.Contains(segment)))
                {
                    continue;
                }

                var name = Path.GetFileNameWithoutExtension(file).Trim();
                if (name.Length == 0 || seenNames.Contains(name) || IsSkipped(name))
                {
                    continue;
                }

                var shortcut = ShortcutResolver.Resolve(file);
                if (shortcut is null || IsSkippedTarget(shortcut.TargetPath))
                {
                    continue;
                }

                // Deduplicate by executable, ignoring arguments: "VLC skinned", command-line
                // variants and duplicate per-user/all-users shortcuts collapse to one app.
                var key = AppIdentity.NormalizePath(shortcut.TargetPath);
                if (key.Length == 0 || !seenTargets.Add(key))
                {
                    continue;
                }

                var iconPath = shortcut.IconPath;
                if (string.IsNullOrWhiteSpace(iconPath) || !File.Exists(iconPath))
                {
                    iconPath = shortcut.TargetPath;
                }

                var workingDirectory = shortcut.WorkingDirectory;
                if (string.IsNullOrWhiteSpace(workingDirectory) && File.Exists(shortcut.TargetPath))
                {
                    workingDirectory = Path.GetDirectoryName(shortcut.TargetPath) ?? "";
                }

                seenNames.Add(name);
                _entries.Add(new AppEntry
                {
                    Id = "lnk:" + AppIdentity.NormalizePath(file),
                    Name = name,
                    TargetPath = shortcut.TargetPath,
                    Arguments = shortcut.Arguments,
                    WorkingDirectory = workingDirectory,
                    IconPath = iconPath,
                    IconIndex = shortcut.IconIndex,
                });
            }
        }
    }

    private void LoadShellAppsFolder(HashSet<string> seenNames, HashSet<string> seenTargets)
    {
        foreach (var app in ShellAppsNative.Enumerate())
        {
            var name = app.Name.Trim();
            var id = app.AppId.Trim();
            if (name.Length == 0 || id.Length == 0 || seenNames.Contains(name) || IsSkipped(name))
            {
                continue;
            }

            if (IsSkippedTarget(id) || Directory.Exists(id))
            {
                continue;
            }

            var isFile = File.Exists(id);
            var target = isFile ? id : "shell:AppsFolder\\" + id;
            var key = isFile ? AppIdentity.NormalizePath(id) : target.ToLowerInvariant();
            if (!seenTargets.Add(key))
            {
                continue;
            }

            seenNames.Add(name);
            _entries.Add(new AppEntry
            {
                Id = "appsfolder:" + id,
                Name = name,
                TargetPath = target,
                IconPath = target,
            });
        }
    }

    public AppEntry? FindByName(string name)
        => _entries.FirstOrDefault(e => e.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public AppEntry? FindByTarget(string? executablePath)
    {
        var normalized = AppIdentity.NormalizePath(executablePath);
        if (normalized.Length == 0)
        {
            return null;
        }

        return _entries.FirstOrDefault(e =>
            AppIdentity.NormalizePath(e.TargetPath).Equals(normalized, StringComparison.OrdinalIgnoreCase)
            || AppIdentity.NormalizePath(e.IconPath).Equals(normalized, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Finds the catalogue entry for a running executable. Packaged apps such as Store Notepad run
    /// from WindowsApps under the same image name as the System32 alias that Start-menu shortcuts
    /// point at, so executables under WindowsApps may match an entry by image name.
    /// </summary>
    public AppEntry? FindForExecutable(string? executablePath)
    {
        var entry = FindByTarget(executablePath);
        if (entry is not null)
        {
            return entry;
        }

        var normalized = AppIdentity.NormalizePath(executablePath);
        if (normalized.Length == 0 || normalized.IndexOf("\\windowsapps\\", StringComparison.OrdinalIgnoreCase) < 0)
        {
            return null;
        }

        var imageName = normalized[(normalized.LastIndexOf('\\') + 1)..];
        if (!imageName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var suffix = "\\" + imageName;
        return _entries.FirstOrDefault(e =>
            AppIdentity.NormalizePath(e.TargetPath).EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            || AppIdentity.NormalizePath(e.IconPath).EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<PinnedApp> DefaultPins()
    {
        var pins = new List<PinnedApp>();
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var preferred in PreferredPins)
        {
            if (pins.Count >= 6)
            {
                break;
            }

            var entry = FindByName(preferred);
            if (entry is null)
            {
                continue;
            }

            var pin = entry.ToPinned();
            if (keys.Add(pin.MatchKey))
            {
                pins.Add(pin);
            }
        }

        if (pins.Count == 0)
        {
            foreach (var entry in _entries.Take(6))
            {
                pins.Add(entry.ToPinned());
            }
        }

        return pins;
    }

    private void AddBuiltIn(AppEntry entry)
    {
        _entries.Add(entry);
    }

    private static bool IsSkipped(string name)
    {
        if (SkippedExactNames.Contains(name))
        {
            return true;
        }

        foreach (var fragment in SkippedNameFragments)
        {
            if (name.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsSkippedTarget(string? target)
    {
        if (string.IsNullOrWhiteSpace(target))
        {
            return true;
        }

        var trimmed = target.Trim().Trim('"');
        if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("file:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (Directory.Exists(trimmed))
        {
            return true;
        }

        var extension = Path.GetExtension(trimmed);
        return extension.Length > 0 && DocumentExtensions.Contains(extension);
    }
}
