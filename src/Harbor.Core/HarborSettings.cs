using System.Text.Json;
using System.Text.Json.Serialization;

namespace Harbor.Core;

public sealed class HarborSettings
{
    public GeneralSettings General { get; set; } = new();
    public TaskbarSettings Taskbar { get; set; } = new();
    public MenuBarSettings MenuBar { get; set; } = new();
    public DockSettings Dock { get; set; } = new();
    public LauncherSettings Launcher { get; set; } = new();
    public DesktopSettings Desktop { get; set; } = new();
    public List<PinnedApp> PinnedApps { get; set; } = [];

    public void Normalize()
    {
        General ??= new GeneralSettings();
        Taskbar ??= new TaskbarSettings();
        MenuBar ??= new MenuBarSettings();
        Dock ??= new DockSettings();
        Launcher ??= new LauncherSettings();
        Desktop ??= new DesktopSettings();
        PinnedApps ??= [];
        General.Normalize();
        Taskbar.Normalize();
        MenuBar.Normalize();
        Dock.Normalize();
        Launcher.Normalize();
        Desktop.Normalize();
    }
}

public sealed class DesktopSettings
{
    /// <summary>
    /// Arrange the desktop icons on a clean column-major grid when Harbor starts (and after a
    /// display change), leaving the cells under the Dock empty. Only icon positions change; no
    /// file is touched, and the original positions are backed up once for "Restore Icon Layout".
    /// </summary>
    public bool AutoTidyIcons { get; set; } = true;

    public void Normalize()
    {
    }
}

public sealed class TaskbarSettings
{
    /// <summary>
    /// Hide the native Windows taskbar entirely so Harbor's menu bar owns the top edge: it is
    /// moved to the bottom edge, auto-hidden and its window hidden. The previous taskbar state is
    /// backed up and restored when Harbor exits or this is turned off (**macOS Desktop Mode** in
    /// the orb or tray menu).
    /// </summary>
    public bool AutoHideNative { get; set; } = true;

    public void Normalize()
    {
    }
}

public sealed class MenuBarSettings
{
    /// <summary>Draw macOS-style traffic-light buttons over the caption of the foreground window.</summary>
    public bool ShowWindowTrafficLights { get; set; } = true;

    public void Normalize()
    {
    }
}

public sealed class GeneralSettings
{
    /// <summary>
    /// Register Harbor in the current user's Run key so it starts at sign-in. Off by default:
    /// startup is opt-in and only written after the user enables it in the tray menu or settings.
    /// </summary>
    public bool StartWithWindows { get; set; }

    public void Normalize()
    {
    }
}

public sealed class DockSettings
{
    public const int CurrentStyleVersion = 5;

    /// <summary>
    /// Style preset version; 4 was the slim, wide macOS-style Dock with a minimum pill length,
    /// and 5 lets the pill hug its icons like upstream Harbor. Missing from older files, so it
    /// starts at 0 and Normalize stamps the current version.
    /// </summary>
    public int StyleVersion { get; set; }

    public double IconSize { get; set; } = 32;
    public double MaxScale { get; set; } = 1.55;
    public double Spacing { get; set; } = 10;
    public double Padding { get; set; } = 12;
    public double CornerRadius { get; set; } = 12;
    public double BottomMargin { get; set; } = 2;
    public double InfluenceRadiusMultiplier { get; set; } = 2.2;
    public bool HideOnFullscreen { get; set; } = true;

    /// <summary>Screen edge the Dock hugs: "bottom" (default), "left" or "right".</summary>
    public string Position { get; set; } = "bottom";

    /// <summary>Hide the Dock off-screen until the pointer reaches its screen edge (or, with Smart Hide, until a window covers it).</summary>
    public bool AutoHide { get; set; }

    /// <summary>With AutoHide on, keep the Dock visible unless a visible window actually overlaps it.</summary>
    public bool SmartHide { get; set; } = true;

    /// <summary>Show a separate Dock tile for every minimized window, next to the Recycle Bin.</summary>
    public bool ShowMinimizedWindows { get; set; }

    /// <summary>Clicking a pinned folder opens its contents as a stack menu instead of a File Explorer window.</summary>
    public bool EnableStacks { get; set; } = true;

    /// <summary>Draw unread-count badges parsed from window titles on Dock icons.</summary>
    public bool ShowBadges { get; set; } = true;

    /// <summary>Draw the running-app indicator dots beneath (or beside) Dock icons.</summary>
    public bool ShowDots { get; set; } = true;

    /// <summary>Play the macOS-style hop when launching an app from the Dock.</summary>
    public bool BounceOnLaunch { get; set; } = true;

    /// <summary>
    /// Minimum glass-pill width in DIPs. 0 (the default since style version 5) fits the pill to
    /// its icons like upstream Harbor; a positive value opens the spacing up gently (capped) so
    /// the Dock keeps a longer silhouette.
    /// </summary>
    public double MinWidth { get; set; }

    public void Normalize()
    {
        if (StyleVersion < 4)
        {
            // Files written by earlier releases carry the old presets explicitly; migrate only
            // when every value still matches an old preset, so custom sizes are kept.
            var isV1Preset = IconSize == 52 && MaxScale == 1.6 && Spacing == 10 && Padding == 10
                && CornerRadius == 22 && BottomMargin == 8 && InfluenceRadiusMultiplier == 2.2;
            var isV2Preset = IconSize == 44 && MaxScale == 1.6 && Spacing == 8 && Padding == 8
                && CornerRadius == 18 && BottomMargin == 4 && InfluenceRadiusMultiplier == 2.2;
            var isV3Preset = IconSize == 32 && MaxScale == 1.55 && Spacing == 6 && Padding == 7
                && CornerRadius == 12 && BottomMargin == 2 && InfluenceRadiusMultiplier == 2.2;
            if (isV1Preset || isV2Preset || isV3Preset)
            {
                IconSize = 32;
                MaxScale = 1.55;
                Spacing = 10;
                Padding = 12;
                CornerRadius = 12;
                BottomMargin = 2;
                MinWidth = 480;
            }

            StyleVersion = 4;
        }

        if (StyleVersion < CurrentStyleVersion)
        {
            // Version 4 shipped with a 480 DIP minimum that stretched sparse Docks into a lot of
            // empty glass. Drop it only when the file still matches that preset, so a width the
            // user picked themselves is preserved.
            var isV4Preset = IconSize == 32 && MaxScale == 1.55 && Spacing == 10 && Padding == 12
                && CornerRadius == 12 && BottomMargin == 2 && InfluenceRadiusMultiplier == 2.2
                && HideOnFullscreen && MinWidth == 480;
            if (isV4Preset)
            {
                MinWidth = 0;
            }

            StyleVersion = CurrentStyleVersion;
        }

        IconSize = Math.Clamp(IconSize, 24, 96);
        MaxScale = Math.Clamp(MaxScale, 1.0, 2.5);
        Spacing = Math.Clamp(Spacing, 0, 32);
        Padding = Math.Clamp(Padding, 4, 32);
        CornerRadius = Math.Clamp(CornerRadius, 0, 48);
        BottomMargin = Math.Clamp(BottomMargin, 0, 80);
        InfluenceRadiusMultiplier = Math.Clamp(InfluenceRadiusMultiplier, 0.5, 5);
        MinWidth = Math.Clamp(MinWidth, 0, 1600);
        Position = DockPlacementInfo.Format(DockPlacementInfo.Parse(Position));
    }
}

public sealed class LauncherSettings
{
    public double IconSize { get; set; } = 72;
    public int Columns { get; set; } = 7;

    /// <summary>Let the desktop ghost through the Launchpad scrim (soft dim instead of solid dim).</summary>
    public bool BlurBackdrop { get; set; } = true;

    public void Normalize()
    {
        IconSize = Math.Clamp(IconSize, 48, 128);
        Columns = Math.Clamp(Columns, 3, 12);
    }
}

public static class SettingsJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Serialize(HarborSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return JsonSerializer.Serialize(settings, Options);
    }

    public static HarborSettings Deserialize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new HarborSettings();
        }

        HarborSettings? settings;
        try
        {
            settings = JsonSerializer.Deserialize<HarborSettings>(json, Options);
        }
        catch (JsonException)
        {
            settings = null;
        }

        settings ??= new HarborSettings();
        settings.Normalize();
        return settings;
    }
}
