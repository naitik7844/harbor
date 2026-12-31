namespace Harbor.Core;

/// <summary>Which screen edge the Dock is attached to.</summary>
public enum DockPlacement
{
    Bottom,
    Left,
    Right,
}

public static class DockPlacementInfo
{
    public static DockPlacement Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "left" => DockPlacement.Left,
        "right" => DockPlacement.Right,
        _ => DockPlacement.Bottom,
    };

    public static string Format(DockPlacement placement) => placement switch
    {
        DockPlacement.Left => "left",
        DockPlacement.Right => "right",
        _ => "bottom",
    };

    public static bool IsVertical(DockPlacement placement) => placement != DockPlacement.Bottom;
}
