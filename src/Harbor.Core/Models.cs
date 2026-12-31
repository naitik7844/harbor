using System.Text.Json.Serialization;

namespace Harbor.Core;

/// <summary>An app pinned to the dock. Persisted in settings so pins survive catalogue rescans.</summary>
public sealed record PinnedApp
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string TargetPath { get; init; } = "";
    public string Arguments { get; init; } = "";
    public string? WorkingDirectory { get; init; }
    public string? IconPath { get; init; }
    public int IconIndex { get; init; }

    /// <summary>Per-pin icon look: "" (automatic), "white", "dark", "brand" or "original".</summary>
    public string IconLook { get; init; } = "";

    /// <summary>Normalized key used to match running windows to this pin.</summary>
    [JsonIgnore]
    public string MatchKey
    {
        get
        {
            if (TargetPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                return AppIdentity.NormalizePath(TargetPath);
            }

            if (IconPath is { Length: > 0 } icon && icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                return AppIdentity.NormalizePath(icon);
            }

            return AppIdentity.NormalizePath(TargetPath);
        }
    }
}

/// <summary>An app discovered from the Start menu or built in.</summary>
public sealed record AppEntry
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string TargetPath { get; init; } = "";
    public string Arguments { get; init; } = "";
    public string? WorkingDirectory { get; init; }
    public string? IconPath { get; init; }
    public int IconIndex { get; init; }

    public PinnedApp ToPinned() => new()
    {
        Id = Id,
        Name = Name,
        TargetPath = TargetPath,
        Arguments = Arguments,
        WorkingDirectory = WorkingDirectory,
        IconPath = IconPath,
        IconIndex = IconIndex,
    };
}

public readonly record struct PixelRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;
}

/// <summary>Snapshot of a top-level window, produced by the Win32 enumerator and filtered in Core.</summary>
public sealed record WindowInfo
{
    public nint Handle { get; init; }
    public int ProcessId { get; init; }
    public string Title { get; init; } = "";
    public string ClassName { get; init; } = "";
    public string ExecutablePath { get; init; } = "";
    public string ProcessName { get; init; } = "";
    public bool IsVisible { get; init; }
    public bool IsCloaked { get; init; }
    public bool IsToolWindow { get; init; }
    public bool HasOwner { get; init; }
    public bool IsMinimized { get; init; }
    public bool IsActive { get; init; }
    public PixelRect Bounds { get; init; }
}

/// <summary>Windows belonging to one application in the dock.</summary>
public sealed record AppWindowGroup
{
    public string Key { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public IReadOnlyList<WindowInfo> Windows { get; init; } = [];

    public WindowInfo? ActiveWindow => Windows.FirstOrDefault(w => w.IsActive);
}

public static class AppIdentity
{
    public static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "";
        }

        var trimmed = path.Trim().Trim('"');
        try
        {
            return Path.GetFullPath(Environment.ExpandEnvironmentVariables(trimmed)).ToLowerInvariant();
        }
        catch (Exception)
        {
            return trimmed.ToLowerInvariant();
        }
    }
}
