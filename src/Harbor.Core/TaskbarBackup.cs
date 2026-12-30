using System.Text.Json;

namespace Harbor.Core;

/// <summary>
/// Serialized taskbar state captured before Harbor hides the native taskbar, plus the pure rules
/// that decide whether a backup is safe to use and whether the current registry state already
/// carries Harbor's own modifications.
/// </summary>
public sealed class TaskbarBackup
{
    // Windows 11 26H2 "TaskbarLocation": 0 = left, 1 = top, 2 = right, 3 = bottom.
    public const int BottomLocation = 3;

    // StuckRects3 Settings layout (classic shell): [8] 2 = always on top, 3 = auto-hide;
    // [12] edge 0 = left, 1 = top, 2 = right, 3 = bottom.
    public const int AutoHideIndex = 8;
    public const int EdgeIndex = 12;
    public const byte AutoHideOn = 3;
    public const byte AutoHideOff = 2;
    public const byte BottomEdge = 3;

    public bool HadLocation { get; set; }
    public int Location { get; set; }
    public string? StuckRects { get; set; }
    public bool AutoHide { get; set; }
    public byte Edge { get; set; } = BottomEdge;

    /// <summary>True when the original setup could not be recovered and a safe default was used.</summary>
    public bool Fallback { get; set; }

    public byte[]? DecodeStuckRects()
    {
        if (string.IsNullOrEmpty(StuckRects))
        {
            return null;
        }

        return Convert.FromBase64String(StuckRects);
    }

    /// <summary>True when the JSON object has every field a complete backup must contain.</summary>
    public static bool HasRequiredJsonFields(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("hadLocation", out _)
                && root.TryGetProperty("location", out _)
                && root.TryGetProperty("stuckRects", out _)
                && root.TryGetProperty("autoHide", out _)
                && root.TryGetProperty("edge", out _);
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public bool IsValid()
    {
        if (Location is < 0 or > BottomLocation || Edge > BottomEdge)
        {
            return false;
        }

        if (StuckRects is null)
        {
            // A missing StuckRects value was a legitimate pre-capture state; only AutoHide=false
            // and the bottom edge make sense in that case.
            return !AutoHide && Edge == BottomEdge;
        }

        if (StuckRects.Length == 0)
        {
            return false;
        }

        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(StuckRects);
        }
        catch (FormatException)
        {
            return false;
        }

        if (bytes.Length <= EdgeIndex)
        {
            return false;
        }

        // The flags recorded next to the bytes must agree with the bytes themselves, otherwise
        // the JSON was edited or only partially recovered.
        return bytes[EdgeIndex] == Edge
            && (bytes[AutoHideIndex] == AutoHideOn) == AutoHide;
    }

    /// <summary>Capture the current state as the user's original setup.</summary>
    public static TaskbarBackup Capture(int? location, byte[]? stuckRects)
    {
        var bytes = stuckRects is { Length: > EdgeIndex } ? (byte[])stuckRects.Clone() : null;
        return new TaskbarBackup
        {
            HadLocation = location.HasValue,
            Location = location ?? 0,
            StuckRects = bytes is null ? null : Convert.ToBase64String(bytes),
            AutoHide = bytes is not null && bytes[AutoHideIndex] == AutoHideOn,
            Edge = bytes is not null ? bytes[EdgeIndex] : BottomEdge,
        };
    }

    /// <summary>
    /// True when the current registry state already looks exactly like Harbor's own applied state
    /// (bottom edge, auto-hide on). Capturing that as the "original" setup would permanently lose
    /// the user's real taskbar configuration.
    /// </summary>
    public static bool IsHarborAppliedState(int? location, byte[]? stuckRects)
    {
        if (location is int value && value != BottomLocation)
        {
            return false;
        }

        if (stuckRects is null || stuckRects.Length <= EdgeIndex)
        {
            return false;
        }

        return stuckRects[AutoHideIndex] == AutoHideOn && stuckRects[EdgeIndex] == BottomEdge;
    }

    /// <summary>
    /// Build a conservative restore target (bottom edge, auto-hide off) for the case where the
    /// backup is missing or unreadable while the taskbar is still in Harbor's modified state.
    /// </summary>
    public static TaskbarBackup CreateSafeDefault(int? location, byte[]? stuckRects)
    {
        var bytes = stuckRects is { Length: > EdgeIndex } ? (byte[])stuckRects.Clone() : null;
        if (bytes is not null)
        {
            bytes[AutoHideIndex] = AutoHideOff;
            bytes[EdgeIndex] = BottomEdge;
        }

        return new TaskbarBackup
        {
            HadLocation = location.HasValue,
            Location = BottomLocation,
            StuckRects = bytes is null ? null : Convert.ToBase64String(bytes),
            AutoHide = false,
            Edge = BottomEdge,
            Fallback = true,
        };
    }
}
