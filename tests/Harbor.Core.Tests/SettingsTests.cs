using Harbor.Core;

namespace Harbor.Core.Tests;

public class SettingsTests
{
    [Fact]
    public void Round_trip_preserves_dock_settings_and_pins()
    {
        var settings = new HarborSettings
        {
            Dock = new DockSettings { IconSize = 60, MaxScale = 1.8, Spacing = 12, HideOnFullscreen = false },
            Launcher = new LauncherSettings { IconSize = 80, Columns = 6 },
            PinnedApps =
            {
                new PinnedApp
                {
                    Id = "builtin:explorer",
                    Name = "File Explorer",
                    TargetPath = @"C:\Windows\explorer.exe",
                    IconPath = @"C:\Windows\explorer.exe",
                },
            },
        };

        var json = SettingsJson.Serialize(settings);
        var restored = SettingsJson.Deserialize(json);

        Assert.Equal(60, restored.Dock.IconSize);
        Assert.Equal(1.8, restored.Dock.MaxScale);
        Assert.Equal(12, restored.Dock.Spacing);
        Assert.False(restored.Dock.HideOnFullscreen);
        Assert.Equal(80, restored.Launcher.IconSize);
        Assert.Equal(6, restored.Launcher.Columns);
        Assert.Single(restored.PinnedApps);
        Assert.Equal("File Explorer", restored.PinnedApps[0].Name);
    }

    [Fact]
    public void General_settings_default_to_not_starting_with_windows_until_enabled()
    {
        var defaults = new HarborSettings();
        defaults.Normalize();
        Assert.False(defaults.General.StartWithWindows);

        // Settings files written by Phase 1 have no "general" section and must inherit the opt-in default.
        var legacy = SettingsJson.Deserialize("{\"dock\":{\"iconSize\":60},\"pinnedApps\":[]}");
        Assert.False(legacy.General.StartWithWindows);
        Assert.Equal(60, legacy.Dock.IconSize);

        var enabled = new HarborSettings { General = new GeneralSettings { StartWithWindows = true } };
        var restored = SettingsJson.Deserialize(SettingsJson.Serialize(enabled));
        Assert.True(restored.General.StartWithWindows);
    }

    [Fact]
    public void Menu_bar_settings_default_to_showing_traffic_lights()
    {
        var defaults = new HarborSettings();
        defaults.Normalize();
        Assert.True(defaults.MenuBar.ShowWindowTrafficLights);

        // Settings files written before Phase 4 have no "menuBar" section and must inherit the default.
        var legacy = SettingsJson.Deserialize("{\"general\":{\"startWithWindows\":true},\"dock\":{\"iconSize\":60}}");
        Assert.True(legacy.MenuBar.ShowWindowTrafficLights);

        var disabled = new HarborSettings { MenuBar = new MenuBarSettings { ShowWindowTrafficLights = false } };
        var json = SettingsJson.Serialize(disabled);
        Assert.Contains("\"menuBar\"", json);
        Assert.False(SettingsJson.Deserialize(json).MenuBar.ShowWindowTrafficLights);
    }

    [Fact]
    public void Taskbar_settings_default_to_auto_hiding_the_native_taskbar()
    {
        var defaults = new HarborSettings();
        defaults.Normalize();
        Assert.True(defaults.Taskbar.AutoHideNative);

        // Settings files written before the taskbar integration have no "taskbar" section.
        var legacy = SettingsJson.Deserialize("{\"general\":{\"startWithWindows\":true},\"dock\":{\"iconSize\":60}}");
        Assert.True(legacy.Taskbar.AutoHideNative);

        var disabled = new HarborSettings { Taskbar = new TaskbarSettings { AutoHideNative = false } };
        var json = SettingsJson.Serialize(disabled);
        Assert.Contains("\"taskbar\"", json);
        Assert.False(SettingsJson.Deserialize(json).Taskbar.AutoHideNative);
    }

    [Fact]
    public void Null_sections_are_replaced_during_normalize()
    {
        var settings = SettingsJson.Deserialize("{\"general\":null,\"taskbar\":null,\"menuBar\":null,\"dock\":null,\"launcher\":null,\"pinnedApps\":null}");
        Assert.NotNull(settings.General);
        Assert.NotNull(settings.Taskbar);
        Assert.NotNull(settings.MenuBar);
        Assert.True(settings.Taskbar.AutoHideNative);
        Assert.NotNull(settings.Dock);
        Assert.NotNull(settings.Launcher);
        Assert.NotNull(settings.PinnedApps);
        Assert.False(settings.General.StartWithWindows);
        Assert.True(settings.MenuBar.ShowWindowTrafficLights);
    }

    [Fact]
    public void Invalid_or_empty_json_falls_back_to_defaults()
    {
        Assert.Equal(32, SettingsJson.Deserialize("").Dock.IconSize);
        Assert.Equal(32, SettingsJson.Deserialize("not json at all").Dock.IconSize);
        Assert.Equal(32, SettingsJson.Deserialize("null").Dock.IconSize);
    }

    [Fact]
    public void Old_default_dock_presets_migrate_to_the_slim_layout()
    {
        const string v1Defaults = """
            {"dock":{"iconSize":52,"maxScale":1.6,"spacing":10,"padding":10,"cornerRadius":22,"bottomMargin":8,"influenceRadiusMultiplier":2.2,"hideOnFullscreen":true}}
            """;

        var migrated = SettingsJson.Deserialize(v1Defaults);
        Assert.Equal(32, migrated.Dock.IconSize);
        Assert.Equal(1.55, migrated.Dock.MaxScale);
        Assert.Equal(10, migrated.Dock.Spacing);
        Assert.Equal(12, migrated.Dock.Padding);
        Assert.Equal(12, migrated.Dock.CornerRadius);
        Assert.Equal(2, migrated.Dock.BottomMargin);
        Assert.Equal(0, migrated.Dock.MinWidth);
        Assert.Equal(DockSettings.CurrentStyleVersion, migrated.Dock.StyleVersion);

        const string v2Defaults = """
            {"dock":{"styleVersion":2,"iconSize":44,"maxScale":1.6,"spacing":8,"padding":8,"cornerRadius":18,"bottomMargin":4,"influenceRadiusMultiplier":2.2,"hideOnFullscreen":true}}
            """;

        var migratedV2 = SettingsJson.Deserialize(v2Defaults);
        Assert.Equal(32, migratedV2.Dock.IconSize);
        Assert.Equal(10, migratedV2.Dock.Spacing);
        Assert.Equal(12, migratedV2.Dock.Padding);
        Assert.Equal(12, migratedV2.Dock.CornerRadius);
        Assert.Equal(2, migratedV2.Dock.BottomMargin);
        Assert.Equal(0, migratedV2.Dock.MinWidth);
        Assert.Equal(DockSettings.CurrentStyleVersion, migratedV2.Dock.StyleVersion);

        const string v3Defaults = """
            {"dock":{"styleVersion":3,"iconSize":32,"maxScale":1.55,"spacing":6,"padding":7,"cornerRadius":12,"bottomMargin":2,"influenceRadiusMultiplier":2.2,"hideOnFullscreen":true}}
            """;

        var migratedV3 = SettingsJson.Deserialize(v3Defaults);
        Assert.Equal(32, migratedV3.Dock.IconSize);
        Assert.Equal(10, migratedV3.Dock.Spacing);
        Assert.Equal(12, migratedV3.Dock.Padding);
        Assert.Equal(12, migratedV3.Dock.CornerRadius);
        Assert.Equal(2, migratedV3.Dock.BottomMargin);
        Assert.Equal(0, migratedV3.Dock.MinWidth);
        Assert.Equal(DockSettings.CurrentStyleVersion, migratedV3.Dock.StyleVersion);

        const string custom = """
            {"dock":{"iconSize":52,"maxScale":1.6,"spacing":12,"padding":10,"cornerRadius":22,"bottomMargin":8,"influenceRadiusMultiplier":2.2,"hideOnFullscreen":true}}
            """;

        var kept = SettingsJson.Deserialize(custom);
        Assert.Equal(52, kept.Dock.IconSize);
        Assert.Equal(12, kept.Dock.Spacing);
        Assert.Equal(0, kept.Dock.MinWidth);
        Assert.Equal(DockSettings.CurrentStyleVersion, kept.Dock.StyleVersion);
    }

    [Fact]
    public void Version_4_default_minimum_width_migrates_to_content_fit_but_custom_width_is_kept()
    {
        const string v4Defaults = """
            {"dock":{"styleVersion":4,"iconSize":32,"maxScale":1.55,"spacing":10,"padding":12,"cornerRadius":12,"bottomMargin":2,"influenceRadiusMultiplier":2.2,"hideOnFullscreen":true,"minWidth":480}}
            """;

        var migrated = SettingsJson.Deserialize(v4Defaults);

        Assert.Equal(32, migrated.Dock.IconSize);
        Assert.Equal(0, migrated.Dock.MinWidth);
        Assert.Equal(DockSettings.CurrentStyleVersion, migrated.Dock.StyleVersion);

        const string v4CustomWidth = """
            {"dock":{"styleVersion":4,"iconSize":32,"maxScale":1.55,"spacing":10,"padding":12,"cornerRadius":12,"bottomMargin":2,"influenceRadiusMultiplier":2.2,"hideOnFullscreen":true,"minWidth":600}}
            """;

        var kept = SettingsJson.Deserialize(v4CustomWidth);

        Assert.Equal(600, kept.Dock.MinWidth);
        Assert.Equal(DockSettings.CurrentStyleVersion, kept.Dock.StyleVersion);
    }

    [Fact]
    public void Normalize_clamps_out_of_range_values()
    {
        var settings = new HarborSettings
        {
            Dock = new DockSettings { IconSize = 5, MaxScale = 99, Spacing = -3, Padding = 100, CornerRadius = 1000, BottomMargin = -10, MinWidth = -5 },
            Launcher = new LauncherSettings { IconSize = 1, Columns = 100 },
        };

        settings.Normalize();

        Assert.Equal(24, settings.Dock.IconSize);
        Assert.Equal(2.5, settings.Dock.MaxScale);
        Assert.Equal(0, settings.Dock.Spacing);
        Assert.Equal(32, settings.Dock.Padding);
        Assert.Equal(48, settings.Dock.CornerRadius);
        Assert.Equal(0, settings.Dock.BottomMargin);
        Assert.Equal(0, settings.Dock.MinWidth);
        Assert.Equal(48, settings.Launcher.IconSize);
        Assert.Equal(12, settings.Launcher.Columns);
    }

    [Fact]
    public void Match_key_prefers_executable_target_then_executable_icon()
    {
        var exePin = new PinnedApp { TargetPath = @"C:\Windows\notepad.exe", IconPath = @"C:\Windows\System32\shell32.dll" };
        Assert.Equal(@"c:\windows\notepad.exe", exePin.MatchKey);

        var uriPin = new PinnedApp { TargetPath = "ms-settings:", IconPath = @"C:\Windows\ImmersiveControlPanel\SystemSettings.exe" };
        Assert.Equal(@"c:\windows\immersivecontrolpanel\systemsettings.exe", uriPin.MatchKey);
    }
}
