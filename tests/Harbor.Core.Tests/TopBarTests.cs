using System.Globalization;
using Harbor.Core;

namespace Harbor.Core.Tests;

public class TopBarTests
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    private static AppWindowGroup Group(string name, params WindowInfo[] windows)
        => new() { Key = name.ToLowerInvariant(), DisplayName = name, Windows = windows };

    private static WindowInfo Window(string title, bool active, nint handle = 1)
        => new() { Handle = handle, Title = title, IsActive = active, ProcessId = 10 };

    [Fact]
    public void Clock_and_date_use_the_short_24_hour_formats()
    {
        var now = new DateTime(2026, 12, 29, 9, 5, 42);

        Assert.Equal("09:05", TopBar.FormatClock(now, English));
        Assert.Equal("Tue 29 Dec", TopBar.FormatDate(now, English));
    }

    [Fact]
    public void Clock_uses_the_supplied_culture()
    {
        var now = new DateTime(2026, 12, 29, 21, 7, 0);
        Assert.Equal("21:07", TopBar.FormatClock(now, English));
    }

    [Theory]
    [InlineData(0, 0, 0, 60)]
    [InlineData(0, 0, 59, 1)]
    [InlineData(12, 34, 15.5, 44.5)]
    [InlineData(23, 59, 30, 30)]
    public void TimeUntilNextMinute_points_at_the_next_minute_boundary(int h, int m, double s, double expectedSeconds)
    {
        var now = new DateTime(2026, 12, 29, h, m, 0).AddSeconds(s);
        Assert.Equal(expectedSeconds, TopBar.TimeUntilNextMinute(now).TotalSeconds, precision: 6);
    }

    [Theory]
    [InlineData(30, 1.0, 30)]
    [InlineData(30, 1.25, 38)]
    [InlineData(30, 1.5, 45)]
    [InlineData(30, 1.75, 53)]
    [InlineData(30, 0, 30)]
    public void BandPixels_matches_the_bar_height_at_each_display_scale(double dip, double scale, int expected)
    {
        Assert.Equal(expected, TopBar.BandPixels(dip, scale));
    }

    [Fact]
    public void FromGroups_returns_the_active_window_with_title_and_app_name()
    {
        var active = Window("my.ini - Notepad", active: true, handle: 42);
        var groups = new[]
        {
            Group("chrome", Window("New Tab", active: false, handle: 7)),
            Group("Notepad", Window("notes.txt - Notepad", active: false, handle: 8), active),
        };

        var state = TopBar.FromGroups(groups);

        Assert.True(state.HasActiveWindow);
        Assert.Equal((nint)42, state.ActiveHandle);
        Assert.Equal("Notepad", state.AppName);
        Assert.Equal("my.ini - Notepad", state.Title);
    }

    [Fact]
    public void FromGroups_returns_an_empty_state_when_no_window_is_active()
    {
        var state = TopBar.FromGroups([Group("chrome", Window("New Tab", active: false))]);

        Assert.False(state.HasActiveWindow);
        Assert.Equal(nint.Zero, state.ActiveHandle);
        Assert.Equal("", state.Title);
        Assert.Empty(TopBar.FromGroups([]).Title);
    }

    [Fact]
    public void FromGroups_falls_back_to_the_app_name_when_the_title_is_blank()
    {
        var state = TopBar.FromGroups([Group("Calculator", Window("   ", active: true, handle: 5))]);

        Assert.Equal("Calculator", state.Title);
        Assert.Equal("Calculator", state.AppName);
        Assert.Equal((nint)5, state.ActiveHandle);
    }
}
