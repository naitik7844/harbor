namespace Harbor.Core;

/// <summary>
/// Matches pinned apps to running window groups. Exact executable keys win; packaged apps
/// (Store Notepad running from WindowsApps, or UWP-style apps hosted by ApplicationFrameHost)
/// fall back to image-name and display-name matching so a pin never shows up twice.
/// </summary>
public static class PinMatcher
{
    public static AppWindowGroup? FindGroup(
        PinnedApp pin,
        IReadOnlyList<AppWindowGroup> groups,
        ISet<string>? claimed = null)
    {
        ArgumentNullException.ThrowIfNull(pin);
        ArgumentNullException.ThrowIfNull(groups);

        // Folder stacks and file pins are not apps; they never claim a running window group.
        if (DockDrop.Classify(pin) != DockPinKind.App)
        {
            return null;
        }

        var key = pin.MatchKey;

        // 1. Exact executable (or fallback) key match.
        foreach (var group in groups)
        {
            if (group.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                return group;
            }
        }

        // 2. Packaged apps such as Store Notepad run from WindowsApps under the same image
        //    name as the System32 alias that pins normally point at.
        if (key.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !WindowFilter.IsFrameHostPath(key))
        {
            var imageName = key[(key.LastIndexOf('\\') + 1)..];
            foreach (var group in groups)
            {
                if (claimed?.Contains(group.Key) == true || WindowFilter.IsFrameKey(group.Key))
                {
                    continue;
                }

                if (group.Key.EndsWith("\\" + imageName, StringComparison.OrdinalIgnoreCase))
                {
                    return group;
                }
            }
        }

        // 3. Apps hosted by ApplicationFrameHost are grouped by title; match by display name.
        var name = pin.Name.Trim();
        if (name.Length == 0)
        {
            return null;
        }

        var expectedFrameKey = WindowFilter.FrameKey(name);
        foreach (var group in groups)
        {
            if (claimed?.Contains(group.Key) == true || !WindowFilter.IsFrameKey(group.Key))
            {
                continue;
            }

            if (group.Key.Equals(expectedFrameKey, StringComparison.OrdinalIgnoreCase)
                || group.DisplayName.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)
                || group.Windows.Any(w => w.Title.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                return group;
            }
        }

        return null;
    }
}
