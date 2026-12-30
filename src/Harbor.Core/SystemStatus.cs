namespace Harbor.Core;

/// <summary>Kind of active network connection shown in the top bar.</summary>
public enum NetworkKind
{
    None,
    Wifi,
    Ethernet,
}

/// <summary>Speaker icon state derived from the master volume and mute flag.</summary>
public enum VolumeIconKind
{
    Muted,
    Zero,
    Low,
    Medium,
    High,
}

/// <summary>
/// Battery icon state: Level0..Level10 fill levels while on battery, Charging0..Charging10
/// (same fill levels with a bolt) while charging, and Unknown when no level is available.
/// </summary>
public enum BatteryIconKind
{
    Unknown,
    Level0,
    Level1,
    Level2,
    Level3,
    Level4,
    Level5,
    Level6,
    Level7,
    Level8,
    Level9,
    Level10,
    Charging0,
    Charging1,
    Charging2,
    Charging3,
    Charging4,
    Charging5,
    Charging6,
    Charging7,
    Charging8,
    Charging9,
    Charging10,
}

/// <summary>Snapshot of the tray-style system indicators on the right of the top bar.</summary>
public sealed record SystemStatusSnapshot
{
    public string InputLanguage { get; init; } = "";
    public NetworkKind Network { get; init; }
    public bool HasAudio { get; init; } = true;
    public int VolumePercent { get; init; }
    public bool Muted { get; init; }
    public bool HasBattery { get; init; }
    public int BatteryPercent { get; init; } = -1;
    public bool Charging { get; init; }
    public bool OnAcPower { get; init; }

    /// <summary>Estimated seconds of battery life left while on battery, or -1 when unknown.</summary>
    public int BatteryLifeSeconds { get; init; } = -1;
}

/// <summary>Pure formatting, bucketing and tooltip text behind the top bar's system indicators.</summary>
public static class SystemStatus
{
    /// <summary>Volume change per mouse-wheel notch, in percentage points.</summary>
    public const int VolumeStep = 2;

    /// <summary>Formats a keyboard layout like Windows' tray: "ENG IN", "ENG US", "DEU DE".</summary>
    public static string FormatInputLanguage(string? iso639Language, string? iso3166Country)
    {
        var language = (iso639Language ?? "").Trim().ToUpperInvariant();
        var country = (iso3166Country ?? "").Trim().ToUpperInvariant();
        if (language.Length == 0)
        {
            return country;
        }

        return country.Length == 0 ? language : language + " " + country;
    }

    public static VolumeIconKind VolumeIcon(int percent, bool muted)
    {
        if (muted)
        {
            return VolumeIconKind.Muted;
        }

        if (percent <= 0)
        {
            return VolumeIconKind.Zero;
        }

        if (percent <= 33)
        {
            return VolumeIconKind.Low;
        }

        return percent <= 66 ? VolumeIconKind.Medium : VolumeIconKind.High;
    }

    public static int ClampPercent(int percent) => Math.Clamp(percent, 0, 100);

    public static int StepVolume(int percent, int delta) => Math.Clamp(percent + delta, 0, 100);

    public static BatteryIconKind BatteryIcon(int percent, bool charging, bool hasBattery)
    {
        if (!hasBattery)
        {
            return BatteryIconKind.Unknown;
        }

        var level = percent < 0 ? 0 : (ClampPercent(percent) + 5) / 10;
        return charging
            ? (BatteryIconKind)((int)BatteryIconKind.Charging0 + level)
            : (BatteryIconKind)((int)BatteryIconKind.Level0 + level);
    }

    public static string FormatBattery(int percent, bool hasBattery)
        => hasBattery && percent >= 0 ? $"{ClampPercent(percent)}%" : "";

    /// <summary>Segoe Fluent Icons glyph shown for a speaker state.</summary>
    public static string VolumeGlyph(VolumeIconKind kind) => kind switch
    {
        VolumeIconKind.Muted => "\uE74F",
        VolumeIconKind.Zero => "\uE992",
        VolumeIconKind.Low => "\uE993",
        VolumeIconKind.Medium => "\uE994",
        _ => "\uE995",
    };

    /// <summary>
    /// Segoe Fluent Icons glyph shown for a battery state. Fluent Icons batteries are horizontal:
    /// on battery E850 (empty) .. E859 with E83F as the solid full icon; charging E85A (empty +
    /// bolt) .. E862, with E83E as the 100% charging icon. E863..E865 in this font version are
    /// leaf icons rather than batteries, so the 90% charging bucket reuses the fullest bolt icon.
    /// </summary>
    public static string BatteryGlyph(BatteryIconKind kind)
    {
        if (kind is >= BatteryIconKind.Charging0 and <= BatteryIconKind.Charging10)
        {
            var level = kind - BatteryIconKind.Charging0;
            return level >= 10 ? "\uE83E" : ((char)(0xE85A + Math.Min(8, level))).ToString();
        }

        if (kind is >= BatteryIconKind.Level0 and <= BatteryIconKind.Level9)
        {
            return ((char)(0xE850 + (kind - BatteryIconKind.Level0))).ToString();
        }

        return kind == BatteryIconKind.Level10 ? "\uE83F" : "\uE850";
    }

    public static string DescribeInputLanguage(string? inputLanguage, bool canSwitch)
    {
        var name = (inputLanguage ?? "").Trim();
        if (name.Length == 0)
        {
            return "Input language";
        }

        return canSwitch ? $"Input language: {name} - click to switch" : $"Input language: {name}";
    }

    public static string DescribeNetwork(NetworkKind kind) => kind switch
    {
        NetworkKind.Wifi => "Wi-Fi connected - click for Wi-Fi",
        NetworkKind.Ethernet => "Ethernet connected - click for Wi-Fi",
        _ => "Not connected - click for Wi-Fi",
    };

    public static string DescribeVolume(int percent, bool muted)
    {
        if (muted)
        {
            return "Muted - click for volume, scroll to adjust";
        }

        return $"Volume {ClampPercent(percent)}% - click for volume, scroll to adjust";
    }

    public static string DescribeBattery(int percent, bool charging, bool onAcPower, bool hasBattery)
    {
        if (!hasBattery)
        {
            return "No battery";
        }

        var level = percent >= 0 ? $"{ClampPercent(percent)}%" : "level unknown";
        var state = charging ? "charging" : onAcPower ? "plugged in" : "on battery";
        return $"Battery {level} - {state} - click for battery details";
    }

    /// <summary>Formats an estimated battery duration ("2 h 15 min", "45 min") or "" when unknown.</summary>
    public static string FormatBatteryDuration(int seconds)
    {
        if (seconds <= 0)
        {
            return "";
        }

        // Truncate to whole minutes (any remainder rounds down) so "59 min 40 s" stays "59 min".
        var minutes = Math.Max(1, seconds / 60);
        var hours = minutes / 60;
        var rest = minutes % 60;
        if (hours == 0)
        {
            return $"{rest} min";
        }

        return rest == 0 ? $"{hours} h" : $"{hours} h {rest} min";
    }
}
