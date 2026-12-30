using Harbor.Core;
using System.Text.Json;

namespace Harbor.Core.Tests;

public class TaskbarBackupTests
{
    private static readonly JsonSerializerOptions CamelCase = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static byte[] Settings(byte autoHide, byte edge)
    {
        var bytes = new byte[48];
        bytes[8] = autoHide;
        bytes[12] = edge;
        bytes[0] = 0x30;
        return bytes;
    }

    [Fact]
    public void Capture_round_trips_through_json_and_keeps_original_bytes()
    {
        var original = Settings(TaskbarBackup.AutoHideOn, edge: 1);
        var backup = TaskbarBackup.Capture(location: 1, original);
        var json = JsonSerializer.Serialize(backup, CamelCase);

        Assert.True(TaskbarBackup.HasRequiredJsonFields(json));
        var restored = JsonSerializer.Deserialize<TaskbarBackup>(json, CamelCase);
        Assert.NotNull(restored);
        Assert.True(restored!.IsValid());
        Assert.True(restored.HadLocation);
        Assert.Equal(1, restored.Location);
        Assert.True(restored.AutoHide);
        Assert.Equal(1, restored.Edge);
        Assert.Equal(original, restored.DecodeStuckRects());
    }

    [Fact]
    public void Capture_handles_missing_or_short_registry_values()
    {
        var missing = TaskbarBackup.Capture(location: null, stuckRects: null);
        Assert.True(missing.IsValid());
        Assert.False(missing.HadLocation);
        Assert.Null(missing.StuckRects);
        Assert.False(missing.AutoHide);
        Assert.Equal(TaskbarBackup.BottomEdge, missing.Edge);

        var shortBytes = TaskbarBackup.Capture(location: 2, new byte[4]);
        Assert.True(shortBytes.IsValid());
        Assert.Null(shortBytes.StuckRects);
        Assert.Equal(2, shortBytes.Location);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"hadLocation\":true,\"location\":3,\"stuckRects\":null,\"autoHide\":false}")]
    public void Required_json_fields_reject_partial_or_corrupt_files(string json)
    {
        Assert.False(TaskbarBackup.HasRequiredJsonFields(json));
    }

    [Fact]
    public void Validation_rejects_mismatched_or_malformed_backups()
    {
        var valid = TaskbarBackup.Capture(3, Settings(TaskbarBackup.AutoHideOff, 3));
        Assert.True(valid.IsValid());

        Assert.False(new TaskbarBackup { Location = 4, StuckRects = valid.StuckRects, AutoHide = false, Edge = 3 }.IsValid());
        Assert.False(new TaskbarBackup { Location = 3, Edge = 4, StuckRects = valid.StuckRects, AutoHide = false }.IsValid());
        Assert.False(new TaskbarBackup { Location = 3, Edge = 3, StuckRects = "not-base64", AutoHide = false }.IsValid());
        Assert.False(new TaskbarBackup { Location = 3, Edge = 3, StuckRects = Convert.ToBase64String(new byte[4]), AutoHide = false }.IsValid());
        Assert.False(new TaskbarBackup { Location = 3, Edge = 2, StuckRects = valid.StuckRects, AutoHide = false }.IsValid());
        Assert.False(new TaskbarBackup { Location = 3, Edge = 3, StuckRects = valid.StuckRects, AutoHide = true }.IsValid());
    }

    [Fact]
    public void Harbor_applied_state_is_detected_so_it_is_never_captured_as_original()
    {
        var applied = Settings(TaskbarBackup.AutoHideOn, TaskbarBackup.BottomEdge);

        Assert.True(TaskbarBackup.IsHarborAppliedState(location: 3, applied));
        Assert.True(TaskbarBackup.IsHarborAppliedState(location: null, applied));
        Assert.False(TaskbarBackup.IsHarborAppliedState(location: 1, applied));
        Assert.False(TaskbarBackup.IsHarborAppliedState(location: 3, Settings(TaskbarBackup.AutoHideOff, 3)));
        Assert.False(TaskbarBackup.IsHarborAppliedState(location: 3, Settings(TaskbarBackup.AutoHideOn, 1)));
        Assert.False(TaskbarBackup.IsHarborAppliedState(location: 3, null));
    }

    [Fact]
    public void Safe_default_backup_turns_auto_hide_off_at_the_bottom_edge()
    {
        var modified = Settings(TaskbarBackup.AutoHideOn, TaskbarBackup.BottomEdge);
        var fallback = TaskbarBackup.CreateSafeDefault(location: 3, modified);

        Assert.True(fallback.Fallback);
        Assert.True(fallback.IsValid());
        Assert.False(fallback.AutoHide);
        Assert.Equal(TaskbarBackup.BottomEdge, fallback.Edge);
        Assert.Equal(3, fallback.Location);
        var bytes = fallback.DecodeStuckRects();
        Assert.NotNull(bytes);
        Assert.Equal(TaskbarBackup.AutoHideOff, bytes![8]);
        Assert.Equal(TaskbarBackup.BottomEdge, bytes[12]);
        Assert.Equal(modified[0], bytes[0]);
        // The fallback must not mutate the array it was built from.
        Assert.Equal(TaskbarBackup.AutoHideOn, modified[8]);
    }
}
