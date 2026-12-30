using System.IO;
using Harbor.App.Interop;
using Harbor.Core;

namespace Harbor.App.Services;

/// <summary>Discovers classic Start-menu shortcuts plus a few built-in Windows apps.</summary>
public sealed class AppCatalogService
{
    private static readonly string[] SkippedNameFragments =
    [
        "uninstall",
        "readme",
        "release notes",
        "documentation",
        "manual",
        "website",
        "homepage",
        "support",
        "feedback",
        "getting started",
        "what's new",
        "license",
        "licence",
    ];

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

    /// <summary>Incremented whenever the Start-menu catalogue is rescanned.</summary>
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
        var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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
                var name = Path.GetFileNameWithoutExtension(file).Trim();
                if (name.Length == 0 || seenNames.Contains(name) || IsSkipped(name))
                {
                    continue;
                }

                var shortcut = ShortcutResolver.Resolve(file);
                if (shortcut is null)
                {
                    continue;
                }

                var key = AppIdentity.NormalizePath(shortcut.TargetPath) + "|" + shortcut.Arguments;
                if (shortcut.TargetPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    key = AppIdentity.NormalizePath(shortcut.TargetPath);
                }

                if (!seenKeys.Add(key))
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

        _entries.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        Version++;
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
            AppIdentity.NormalizePath(e.TargetPath).EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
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
        foreach (var fragment in SkippedNameFragments)
        {
            if (name.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
