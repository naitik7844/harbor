namespace Harbor.Core;

/// <summary>Decides which top-level windows belong in the dock and groups them per application.</summary>
public static class WindowFilter
{
    private static readonly HashSet<string> SystemClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Windows.UI.Core.CoreWindow",
        "ApplicationManager_DesktopShellWindow",
        "MultitaskingViewFrame",
        "TaskListThumbnailWnd",
        "ForegroundStaging",
        "Xaml_WindowedPopupClass",
        "Shell_InputSwitchTopLevelWindow",
        "NativeHWNDHost",
    };

    public static bool IsDockable(WindowInfo window, int ownProcessId)
    {
        ArgumentNullException.ThrowIfNull(window);

        if (window.ProcessId <= 0 || window.ProcessId == ownProcessId)
        {
            return false;
        }

        if (!window.IsVisible || window.IsCloaked || window.IsToolWindow || window.HasOwner)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(window.Title))
        {
            return false;
        }

        if (SystemClasses.Contains(window.ClassName))
        {
            return false;
        }

        // Minimised windows keep their restored size in GetWindowRect on most systems, but guard
        // against degenerate windows anyway.
        if (!window.IsMinimized && (window.Bounds.Width < 1 || window.Bounds.Height < 1))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// UWP-style packaged apps (Settings, Calculator, Photos...) render inside
    /// ApplicationFrameHost.exe, which is shared by several unrelated apps. Those windows are
    /// grouped by title instead of by host executable.
    /// </summary>
    public const string FrameHostImage = "applicationframehost.exe";

    private const string FrameKeyPrefix = "frame:";

    public static bool IsFrameHostPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var trimmed = path.Trim().Trim('"').TrimEnd('\\', '/');
        var name = trimmed[(trimmed.LastIndexOfAny(['\\', '/']) + 1)..];
        return name.Equals(FrameHostImage, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsFrameHostProcess(string? processName)
        => string.Equals(processName?.Trim(), "ApplicationFrameHost", StringComparison.OrdinalIgnoreCase);

    public static bool IsFrameKey(string? key)
        => key is not null && key.StartsWith(FrameKeyPrefix, StringComparison.Ordinal);

    public static string FrameKey(string? title)
        => FrameKeyPrefix + (title ?? "").Trim().ToLowerInvariant();

    public static string GroupKey(WindowInfo window)
    {
        ArgumentNullException.ThrowIfNull(window);

        var normalized = AppIdentity.NormalizePath(window.ExecutablePath);
        if (normalized.Length > 0)
        {
            return IsFrameHostPath(normalized) ? FrameKey(window.Title) : normalized;
        }

        if (IsFrameHostProcess(window.ProcessName))
        {
            return FrameKey(window.Title);
        }

        var process = window.ProcessName.Trim().ToLowerInvariant();
        return process.Length > 0 ? "proc:" + process : "pid:" + window.ProcessId.ToString();
    }

    public static IReadOnlyList<AppWindowGroup> Group(IEnumerable<WindowInfo> windows, int ownProcessId)
    {
        ArgumentNullException.ThrowIfNull(windows);

        var grouped = new Dictionary<string, List<WindowInfo>>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (var window in windows)
        {
            if (!IsDockable(window, ownProcessId))
            {
                continue;
            }

            var key = GroupKey(window);
            if (!grouped.TryGetValue(key, out var list))
            {
                list = [];
                grouped[key] = list;
                order.Add(key);
            }

            list.Add(window);
        }

        var result = new List<AppWindowGroup>(order.Count);
        foreach (var key in order)
        {
            var list = grouped[key];
            // Active window first, then most recently titled windows in a stable order.
            var ordered = list
                .OrderByDescending(w => w.IsActive)
                .ThenBy(w => w.Title, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var displayName = IsFrameKey(key)
                ? ordered[0].Title
                : list
                    .Select(w => w.ProcessName)
                    .FirstOrDefault(n => !string.IsNullOrWhiteSpace(n));

            if (string.IsNullOrWhiteSpace(displayName))
            {
                displayName = ordered[0].Title;
            }

            result.Add(new AppWindowGroup
            {
                Key = key,
                DisplayName = displayName,
                Windows = ordered,
            });
        }

        return result;
    }
}
