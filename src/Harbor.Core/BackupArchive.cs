using System.Globalization;

namespace Harbor.Core;

/// <summary>
/// Names timestamped archives for unreadable backup files. Repeated corruption must not overwrite
/// earlier damaged copies, which are useful evidence when diagnosing a failed recovery.
/// </summary>
public static class BackupArchive
{
    private const string TimestampFormat = "yyyyMMdd'T'HHmmssfff'Z'";

    public static string CorruptPath(string backupPath, DateTimeOffset utcNow, Func<string, bool>? exists = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(backupPath);
        exists ??= File.Exists;

        var stamp = utcNow.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture);
        var candidate = $"{backupPath}.corrupt-{stamp}";
        var suffix = 1;
        while (exists(candidate))
        {
            candidate = $"{backupPath}.corrupt-{stamp}-{suffix}";
            suffix++;
        }

        return candidate;
    }
}
