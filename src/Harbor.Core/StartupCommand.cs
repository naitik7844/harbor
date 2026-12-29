namespace Harbor.Core;

/// <summary>
/// Formats and compares the per-user Run key command used for "Start with Windows".
/// The registry itself is touched only by the WPF app.
/// </summary>
public static class StartupCommand
{
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "Harbor";

    /// <summary>Run-key command for an executable: the full path wrapped in quotes.</summary>
    public static string Format(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new ArgumentException("An executable path is required.", nameof(executablePath));
        }

        var trimmed = executablePath.Trim().Trim('"');
        try
        {
            trimmed = Path.GetFullPath(Environment.ExpandEnvironmentVariables(trimmed));
        }
        catch (Exception)
        {
            // Keep the expanded string as-is when it is not a valid path.
        }

        return "\"" + trimmed + "\"";
    }

    /// <summary>Extracts the executable from a Run-key command (quoted or bare path).</summary>
    public static string? ExecutableFrom(string? command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return null;
        }

        var trimmed = command.Trim();
        if (trimmed[0] == '"')
        {
            var end = trimmed.IndexOf('"', 1);
            return end > 1 ? trimmed[1..end] : null;
        }

        var space = trimmed.IndexOf(' ');
        return space < 0 ? trimmed : trimmed[..space];
    }

    /// <summary>True when <paramref name="command"/> launches exactly this executable with no arguments.</summary>
    public static bool Matches(string? command, string executablePath)
    {
        var existing = ExecutableFrom(command);
        if (existing is null)
        {
            return false;
        }

        var trimmed = command!.Trim();
        string remainder;
        if (trimmed[0] == '"')
        {
            var end = trimmed.IndexOf('"', 1);
            remainder = end < 0 ? "" : trimmed[(end + 1)..];
        }
        else
        {
            var space = trimmed.IndexOf(' ');
            remainder = space < 0 ? "" : trimmed[space..];
        }

        return remainder.Trim().Length == 0
            && AppIdentity.NormalizePath(existing).Equals(
                AppIdentity.NormalizePath(executablePath),
                StringComparison.Ordinal);
    }
}
