using System.Text.RegularExpressions;

namespace Harbor.Core;

/// <summary>
/// Reads unread-count badges that chat and mail apps put in their window titles, for example
/// "(3) WhatsApp", "Inbox (12) - Gmail" or "Chats (5)". Years and other parenthesised numbers
/// such as "Movie (2013)" are deliberately ignored.
/// </summary>
public static class WindowBadges
{
    private static readonly Regex CountPattern = new(
        @"^\s*\((\d{1,3})\+?\)|\b(?:inbox|chats?|messages?|unread|notifications?)\s*\((\d{1,3})\+?\)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>Parses the largest unread count in a window title, or 0 when none is present.</summary>
    public static int Parse(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return 0;
        }

        var best = 0;
        foreach (Match match in CountPattern.Matches(title))
        {
            var digits = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
            if (int.TryParse(digits, out var count))
            {
                best = Math.Max(best, count);
            }
        }

        return best;
    }

    /// <summary>Largest badge count across one app's open windows.</summary>
    public static int ForWindows(IEnumerable<string?> titles)
    {
        var best = 0;
        foreach (var title in titles)
        {
            best = Math.Max(best, Parse(title));
        }

        return best;
    }

    /// <summary>Formats a count for the red Dock bubble ("99+" above 99), or null when empty.</summary>
    public static string? Format(int count)
        => count <= 0 ? null : count > 99 ? "99+" : count.ToString();
}
