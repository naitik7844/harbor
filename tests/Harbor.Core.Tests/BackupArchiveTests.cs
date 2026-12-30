using Harbor.Core;

namespace Harbor.Core.Tests;

public class BackupArchiveTests
{
    [Fact]
    public void Corrupt_archives_include_a_sortable_utc_timestamp()
    {
        var timestamp = new DateTimeOffset(2026, 12, 30, 7, 15, 30, 123, TimeSpan.Zero);

        var path = BackupArchive.CorruptPath(@"C:\data\taskbar-backup.json", timestamp);

        Assert.Equal(@"C:\data\taskbar-backup.json.corrupt-20261230T071530123Z", path);
    }

    [Fact]
    public void Corrupt_archives_normalize_offsets_to_utc()
    {
        var timestamp = new DateTimeOffset(2026, 12, 30, 9, 15, 30, 123, TimeSpan.FromHours(2));

        var path = BackupArchive.CorruptPath(@"C:\data\appearance-backup.json", timestamp);

        Assert.Equal(@"C:\data\appearance-backup.json.corrupt-20261230T071530123Z", path);
    }

    [Fact]
    public void Repeated_corruption_in_the_same_millisecond_never_overwrites_previous_evidence()
    {
        var timestamp = new DateTimeOffset(2026, 12, 30, 7, 15, 30, 123, TimeSpan.Zero);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            @"C:\data\desktop-icons-backup.json.corrupt-20261230T071530123Z",
            @"C:\data\desktop-icons-backup.json.corrupt-20261230T071530123Z-1",
        };

        var first = BackupArchive.CorruptPath(@"C:\data\desktop-icons-backup.json", timestamp, taken.Contains);
        taken.Add(first);
        var second = BackupArchive.CorruptPath(@"C:\data\desktop-icons-backup.json", timestamp, taken.Contains);

        Assert.Equal(@"C:\data\desktop-icons-backup.json.corrupt-20261230T071530123Z-2", first);
        Assert.Equal(@"C:\data\desktop-icons-backup.json.corrupt-20261230T071530123Z-3", second);
    }
}
