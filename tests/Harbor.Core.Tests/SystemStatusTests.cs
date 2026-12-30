using Harbor.Core;

namespace Harbor.Core.Tests;

public class SystemStatusTests
{
    [Theory]
    [InlineData("eng", "IN", "ENG IN")]
    [InlineData("ENG", "us", "ENG US")]
    [InlineData(" deu ", " de ", "DEU DE")]
    [InlineData("eng", "", "ENG")]
    [InlineData("", "IN", "IN")]
    [InlineData(null, null, "")]
    public void FormatInputLanguage_uses_the_windows_tray_style(string? language, string? country, string expected)
    {
        Assert.Equal(expected, SystemStatus.FormatInputLanguage(language, country));
    }

    [Theory]
    [InlineData(0, false, VolumeIconKind.Zero)]
    [InlineData(1, false, VolumeIconKind.Low)]
    [InlineData(33, false, VolumeIconKind.Low)]
    [InlineData(34, false, VolumeIconKind.Medium)]
    [InlineData(66, false, VolumeIconKind.Medium)]
    [InlineData(67, false, VolumeIconKind.High)]
    [InlineData(100, false, VolumeIconKind.High)]
    [InlineData(50, true, VolumeIconKind.Muted)]
    [InlineData(0, true, VolumeIconKind.Muted)]
    public void VolumeIcon_buckets_volume_and_prefers_mute(int percent, bool muted, VolumeIconKind expected)
    {
        Assert.Equal(expected, SystemStatus.VolumeIcon(percent, muted));
    }

    [Theory]
    [InlineData(50, 2, 52)]
    [InlineData(99, 2, 100)]
    [InlineData(100, 2, 100)]
    [InlineData(1, -2, 0)]
    [InlineData(0, -2, 0)]
    public void StepVolume_clamps_to_0_100(int percent, int delta, int expected)
    {
        Assert.Equal(expected, SystemStatus.StepVolume(percent, delta));
    }

    [Theory]
    [InlineData(0, false, true, BatteryIconKind.Level0)]
    [InlineData(4, false, true, BatteryIconKind.Level0)]
    [InlineData(5, false, true, BatteryIconKind.Level1)]
    [InlineData(87, false, true, BatteryIconKind.Level9)]
    [InlineData(89, false, true, BatteryIconKind.Level9)]
    [InlineData(95, false, true, BatteryIconKind.Level10)]
    [InlineData(100, false, true, BatteryIconKind.Level10)]
    [InlineData(87, true, true, BatteryIconKind.Charging9)]
    [InlineData(100, true, true, BatteryIconKind.Charging10)]
    [InlineData(0, true, true, BatteryIconKind.Charging0)]
    [InlineData(50, false, false, BatteryIconKind.Unknown)]
    public void BatteryIcon_rounds_to_the_nearest_tenth_and_marks_charging(
        int percent, bool charging, bool hasBattery, BatteryIconKind expected)
    {
        Assert.Equal(expected, SystemStatus.BatteryIcon(percent, charging, hasBattery));
    }

    [Fact]
    public void BatteryIcon_treats_an_unknown_percent_as_empty_and_clamps_out_of_range_values()
    {
        Assert.Equal(BatteryIconKind.Level0, SystemStatus.BatteryIcon(-1, false, true));
        Assert.Equal(BatteryIconKind.Level10, SystemStatus.BatteryIcon(140, false, true));
        Assert.Equal(BatteryIconKind.Charging10, SystemStatus.BatteryIcon(250, true, true));
    }

    [Fact]
    public void VolumeGlyph_matches_the_speaker_state()
    {
        Assert.Equal("\uE74F", SystemStatus.VolumeGlyph(VolumeIconKind.Muted));
        Assert.Equal("\uE992", SystemStatus.VolumeGlyph(VolumeIconKind.Zero));
        Assert.Equal("\uE993", SystemStatus.VolumeGlyph(VolumeIconKind.Low));
        Assert.Equal("\uE994", SystemStatus.VolumeGlyph(VolumeIconKind.Medium));
        Assert.Equal("\uE995", SystemStatus.VolumeGlyph(VolumeIconKind.High));
    }

    [Theory]
    [InlineData(BatteryIconKind.Unknown, "\uE850")]
    [InlineData(BatteryIconKind.Level0, "\uE850")]
    [InlineData(BatteryIconKind.Level1, "\uE851")]
    [InlineData(BatteryIconKind.Level5, "\uE855")]
    [InlineData(BatteryIconKind.Level9, "\uE859")]
    [InlineData(BatteryIconKind.Level10, "\uE83F")]
    [InlineData(BatteryIconKind.Charging0, "\uE85A")]
    [InlineData(BatteryIconKind.Charging1, "\uE85B")]
    [InlineData(BatteryIconKind.Charging5, "\uE85F")]
    [InlineData(BatteryIconKind.Charging8, "\uE862")]
    [InlineData(BatteryIconKind.Charging9, "\uE862")]
    [InlineData(BatteryIconKind.Charging10, "\uE83E")]
    public void BatteryGlyph_uses_only_battery_icons_from_segoe_fluent_icons(BatteryIconKind kind, string expected)
    {
        var glyph = SystemStatus.BatteryGlyph(kind);
        Assert.Equal(expected, glyph);

        // E863..E865 render as leaf icons in this font version, never as charging batteries.
        Assert.DoesNotContain(glyph, new[] { "\uE863", "\uE864", "\uE865" });
    }

    [Fact]
    public void FormatBattery_shows_a_percent_only_when_a_battery_level_is_known()
    {
        Assert.Equal("87%", SystemStatus.FormatBattery(87, true));
        Assert.Equal("0%", SystemStatus.FormatBattery(0, true));
        Assert.Equal("", SystemStatus.FormatBattery(-1, true));
        Assert.Equal("", SystemStatus.FormatBattery(87, false));
    }

    [Fact]
    public void Tooltips_describe_the_current_state_and_action()
    {
        Assert.Equal("Input language: ENG IN - click to switch", SystemStatus.DescribeInputLanguage("ENG IN", true));
        Assert.Equal("Input language: ENG IN", SystemStatus.DescribeInputLanguage("ENG IN", false));
        Assert.Equal("Wi-Fi connected - click for Wi-Fi", SystemStatus.DescribeNetwork(NetworkKind.Wifi));
        Assert.Equal("Ethernet connected - click for Wi-Fi", SystemStatus.DescribeNetwork(NetworkKind.Ethernet));
        Assert.Equal("Not connected - click for Wi-Fi", SystemStatus.DescribeNetwork(NetworkKind.None));
        Assert.Equal("Volume 40% - click for volume, scroll to adjust", SystemStatus.DescribeVolume(40, false));
        Assert.Equal("Muted - click for volume, scroll to adjust", SystemStatus.DescribeVolume(40, true));
        Assert.Equal("Battery 87% - charging - click for battery details", SystemStatus.DescribeBattery(87, true, true, true));
        Assert.Equal("Battery 87% - on battery - click for battery details", SystemStatus.DescribeBattery(87, false, false, true));
        Assert.Equal("Battery 100% - plugged in - click for battery details", SystemStatus.DescribeBattery(100, false, true, true));
        Assert.Equal("Battery level unknown - on battery - click for battery details", SystemStatus.DescribeBattery(-1, false, false, true));
        Assert.Equal("No battery", SystemStatus.DescribeBattery(-1, false, true, false));
    }

    [Fact]
    public void FormatBatteryDuration_formats_estimated_time_left()
    {
        Assert.Equal("", SystemStatus.FormatBatteryDuration(-1));
        Assert.Equal("", SystemStatus.FormatBatteryDuration(0));
        Assert.Equal("1 min", SystemStatus.FormatBatteryDuration(20));
        Assert.Equal("45 min", SystemStatus.FormatBatteryDuration(45 * 60));
        Assert.Equal("59 min", SystemStatus.FormatBatteryDuration((59 * 60) + 40));
        Assert.Equal("1 h", SystemStatus.FormatBatteryDuration(60 * 60));
        Assert.Equal("2 h 15 min", SystemStatus.FormatBatteryDuration((2 * 3600) + (15 * 60)));
    }
}
