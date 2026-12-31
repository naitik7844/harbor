using System.IO;

namespace Harbor.Core;

public enum DockPinKind
{
    App,
    Folder,
    File,
}

/// <summary>Helpers for turning files, folders and executables dropped onto the Dock into pins.</summary>
public static class DockDrop
{
    private static readonly HashSet<string> AppExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".lnk", ".bat", ".cmd", ".com", ".msc", ".msi", ".appref-ms", ".url",
    };

    public static DockPinKind Classify(PinnedApp pin)
    {
        ArgumentNullException.ThrowIfNull(pin);
        var target = pin.TargetPath?.Trim().Trim('"') ?? "";
        if (target.Length == 0)
        {
            return DockPinKind.App;
        }

        if (Directory.Exists(target))
        {
            return DockPinKind.Folder;
        }

        var extension = Path.GetExtension(target);
        if (AppExtensions.Contains(extension) || !Path.IsPathFullyQualified(target))
        {
            return DockPinKind.App;
        }

        return File.Exists(target) ? DockPinKind.File : DockPinKind.App;
    }

    public static string DisplayName(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "Pinned item";
        }

        var trimmed = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        var name = Path.GetFileName(trimmed);
        if (string.IsNullOrWhiteSpace(name))
        {
            name = trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            name = Path.GetFileName(name);
        }

        if (Directory.Exists(trimmed))
        {
            return string.IsNullOrWhiteSpace(name) ? trimmed : name;
        }

        var withoutExtension = Path.GetFileNameWithoutExtension(name);
        return string.IsNullOrWhiteSpace(withoutExtension) ? (string.IsNullOrWhiteSpace(name) ? trimmed : name) : withoutExtension;
    }

    /// <summary>
    /// Builds a pin for a dropped path. Executables and shortcuts become app pins, directories
    /// become folder stacks, and other files become file pins.
    /// </summary>
    public static PinnedApp CreatePin(
        string path,
        string? name = null,
        string? arguments = null,
        string? workingDirectory = null,
        string? iconPath = null,
        int iconIndex = 0)
    {
        var trimmed = Environment.ExpandEnvironmentVariables((path ?? "").Trim().Trim('"'));
        var target = trimmed;
        try
        {
            if (Path.IsPathFullyQualified(trimmed))
            {
                target = Path.GetFullPath(trimmed);
            }
        }
        catch (Exception)
        {
        }

        var resolvedName = string.IsNullOrWhiteSpace(name) ? DisplayName(target) : name.Trim();
        return new PinnedApp
        {
            Id = "dock:" + AppIdentity.NormalizePath(target),
            Name = resolvedName,
            TargetPath = target,
            Arguments = arguments ?? "",
            WorkingDirectory = workingDirectory,
            IconPath = string.IsNullOrWhiteSpace(iconPath) ? target : iconPath,
            IconIndex = iconIndex,
        };
    }
}
