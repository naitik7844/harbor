using System.Globalization;

namespace Harbor.Core;

/// <summary>What the top bar shows for the current foreground app.</summary>
public sealed record TopBarState
{
    public nint ActiveHandle { get; init; }
    public string AppName { get; init; } = "";
    public string Title { get; init; } = "";
    public bool HasActiveWindow => ActiveHandle != 0;
}

/// <summary>Pure helpers behind the system bar: clock text and active-window state.</summary>
public static class TopBar
{
    public const string ClockFormat = "HH:mm";
    public const string DateFormat = "ddd d MMM";

    public static string FormatClock(DateTime now, CultureInfo? culture = null)
        => now.ToString(ClockFormat, culture ?? CultureInfo.CurrentCulture);

    public static string FormatDate(DateTime now, CultureInfo? culture = null)
        => now.ToString(DateFormat, culture ?? CultureInfo.CurrentCulture);

    /// <summary>
    /// Height in physical pixels of the bar's reserved top band (AppBar) at a display scale.
    /// 30 DIP is 38 px at 125 %, so the shell reserves the same strip the bar paints.
    /// </summary>
    public static int BandPixels(double heightDip, double scale)
        => Math.Max(1, (int)Math.Round(heightDip * (scale > 0 ? scale : 1.0), MidpointRounding.AwayFromZero));

    /// <summary>Time left until the clock text changes (the next whole minute).</summary>
    public static TimeSpan TimeUntilNextMinute(DateTime now)
    {
        var start = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, now.Kind);
        return start.AddMinutes(1) - now;
    }

    /// <summary>Find the foreground window in the tracker's groups; empty state when there is none.</summary>
    public static TopBarState FromGroups(IReadOnlyList<AppWindowGroup> groups)
    {
        ArgumentNullException.ThrowIfNull(groups);

        foreach (var group in groups)
        {
            if (group.ActiveWindow is not { } active)
            {
                continue;
            }

            var title = string.IsNullOrWhiteSpace(active.Title) ? group.DisplayName : active.Title.Trim();
            var appName = string.IsNullOrWhiteSpace(group.DisplayName) ? title : group.DisplayName.Trim();
            return new TopBarState
            {
                ActiveHandle = active.Handle,
                AppName = appName,
                Title = title,
            };
        }

        return new TopBarState();
    }
}
