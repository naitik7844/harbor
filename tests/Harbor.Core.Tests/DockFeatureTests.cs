using Harbor.Core;

namespace Harbor.Core.Tests;

public class WindowBadgesTests
{
    [Theory]
    [InlineData("(3) WhatsApp", 3)]
    [InlineData("Inbox (12) - Gmail", 12)]
    [InlineData("Chats (5)", 5)]
    [InlineData("(150+) Slack", 150)]
    [InlineData("Movie (2013)", 0)]
    [InlineData("Notepad", 0)]
    [InlineData("", 0)]
    [InlineData(null, 0)]
    public void Parses_unread_counts_from_titles(string? title, int expected)
    {
        Assert.Equal(expected, WindowBadges.Parse(title));
    }

    [Fact]
    public void Largest_count_across_windows_and_title_matches_wins()
    {
        Assert.Equal(7, WindowBadges.ForWindows(["(2) WhatsApp", "Inbox (7) - Gmail", "Movie (2013)"]));
        Assert.Equal(9, WindowBadges.Parse("(3) Inbox (9)"));
    }

    [Fact]
    public void Formats_large_counts_as_99_plus()
    {
        Assert.Null(WindowBadges.Format(0));
        Assert.Equal("4", WindowBadges.Format(4));
        Assert.Equal("99", WindowBadges.Format(99));
        Assert.Equal("99+", WindowBadges.Format(100));
    }
}

public class DockAutoHideTests
{
    [Fact]
    public void Detects_window_overlap_with_dock()
    {
        var dock = new PixelRect(400, 1000, 500, 50);
        Assert.True(DockAutoHide.AnyOverlap(dock, [new PixelRect(0, 0, 1920, 1080)]));
        Assert.False(DockAutoHide.AnyOverlap(dock, [new PixelRect(0, 0, 1920, 900)]));
        Assert.False(DockAutoHide.AnyOverlap(dock, [new PixelRect(0, 0, 0, 0)]));
    }

    [Fact]
    public void Detects_cursor_at_reveal_edge_for_each_placement()
    {
        var bottom = new PixelRect(300, 1080, 500, 1);
        Assert.True(DockAutoHide.IsCursorAtEdge(500, 1079, bottom, DockPlacement.Bottom));
        Assert.False(DockAutoHide.IsCursorAtEdge(100, 1079, bottom, DockPlacement.Bottom));

        var left = new PixelRect(0, 200, 1, 500);
        Assert.True(DockAutoHide.IsCursorAtEdge(1, 400, left, DockPlacement.Left));
        Assert.False(DockAutoHide.IsCursorAtEdge(40, 400, left, DockPlacement.Left));

        var right = new PixelRect(1919, 200, 1, 500);
        Assert.True(DockAutoHide.IsCursorAtEdge(1918, 400, right, DockPlacement.Right));
        Assert.False(DockAutoHide.IsCursorAtEdge(1880, 400, right, DockPlacement.Right));
    }

    [Fact]
    public void Smart_hide_keeps_dock_up_when_desktop_is_front_or_no_overlap()
    {
        Assert.True(DockAutoHide.ShouldKeepVisible(false, false, false, false, false, true, false, true));
        Assert.True(DockAutoHide.ShouldKeepVisible(false, false, false, false, false, true, false, false));
        Assert.False(DockAutoHide.ShouldKeepVisible(false, false, false, false, false, true, true, false));
        Assert.False(DockAutoHide.ShouldKeepVisible(false, false, false, false, false, false, false, false));
        Assert.True(DockAutoHide.ShouldKeepVisible(true, false, false, false, false, true, true, false));
        Assert.True(DockAutoHide.ShouldKeepVisible(false, false, false, false, true, false, true, false));
    }
}

public class DockPlacementTests
{
    [Theory]
    [InlineData("bottom", DockPlacement.Bottom)]
    [InlineData("left", DockPlacement.Left)]
    [InlineData("right", DockPlacement.Right)]
    [InlineData("LEFT", DockPlacement.Left)]
    [InlineData("weird", DockPlacement.Bottom)]
    [InlineData(null, DockPlacement.Bottom)]
    public void Parses_placement_names(string? value, DockPlacement expected)
    {
        Assert.Equal(expected, DockPlacementInfo.Parse(value));
        Assert.Equal(value?.Trim().ToLowerInvariant() == "left" || value?.Trim().ToLowerInvariant() == "right",
            DockPlacementInfo.IsVertical(expected));
    }

    [Fact]
    public void Settings_round_trip_new_dock_options()
    {
        var settings = new HarborSettings
        {
            Dock = new DockSettings
            {
                Position = "RIGHT",
                AutoHide = true,
                SmartHide = false,
                ShowMinimizedWindows = true,
                EnableStacks = false,
                ShowBadges = false,
                ShowDots = false,
                BounceOnLaunch = false,
            },
        };
        settings.Normalize();
        Assert.Equal("right", settings.Dock.Position);

        var restored = SettingsJson.Deserialize(SettingsJson.Serialize(settings));
        Assert.Equal("right", restored.Dock.Position);
        Assert.True(restored.Dock.AutoHide);
        Assert.False(restored.Dock.SmartHide);
        Assert.True(restored.Dock.ShowMinimizedWindows);
        Assert.False(restored.Dock.EnableStacks);
        Assert.False(restored.Dock.ShowBadges);
        Assert.False(restored.Dock.ShowDots);
        Assert.False(restored.Dock.BounceOnLaunch);
    }
}

public class DockDropTests
{
    [Fact]
    public void Classifies_files_folders_and_apps()
    {
        var temp = Path.Combine(Path.GetTempPath(), "harbor-dock-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var folder = DockDrop.CreatePin(temp);
            Assert.Equal(DockPinKind.Folder, DockDrop.Classify(folder));
            Assert.Equal(Path.GetFileName(temp), folder.Name);

            var document = Path.Combine(temp, "notes.txt");
            File.WriteAllText(document, "hi");
            var file = DockDrop.CreatePin(document);
            Assert.Equal(DockPinKind.File, DockDrop.Classify(file));
            Assert.Equal("notes", file.Name);

            var exe = new PinnedApp { TargetPath = @"C:\Windows\System32\notepad.exe" };
            Assert.Equal(DockPinKind.App, DockDrop.Classify(exe));
            Assert.Equal(DockPinKind.App, DockDrop.Classify(new PinnedApp { TargetPath = "ms-settings:" }));
        }
        finally
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (Exception)
            {
            }
        }
    }

    [Fact]
    public void Folder_and_file_pins_never_match_running_window_groups()
    {
        var temp = Path.Combine(Path.GetTempPath(), "harbor-dock-pin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var pin = DockDrop.CreatePin(temp);
            var group = new AppWindowGroup
            {
                Key = AppIdentity.NormalizePath(temp),
                DisplayName = "Folder",
                Windows = [new WindowInfo { Handle = 1, Title = "Folder", IsVisible = true }],
            };
            Assert.Null(PinMatcher.FindGroup(pin, [group]));
        }
        finally
        {
            try
            {
                Directory.Delete(temp, recursive: true);
            }
            catch (Exception)
            {
            }
        }
    }
}
