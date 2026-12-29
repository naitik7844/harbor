namespace Harbor.Core;

/// <summary>Which curated menu set fits an application that does not expose a classic Win32 menu.</summary>
public enum AppMenuProfile
{
    Generic,
    Chromium,
    Chrome,
    Edge,
    Brave,
    Vivaldi,
    Opera,
    Explorer,
    Notepad,
}

/// <summary>
/// Picks the menu profile for an app. Modern apps draw their own title bar and keep no HMENU, so
/// Harbor maps the common ones to verified keyboard shortcuts and falls back to a small generic
/// set of real commands for everything else.
/// </summary>
public static class AppMenuProfiles
{
    public static AppMenuProfile Resolve(string? executablePath, string? processName, string? className, string? displayName)
    {
        var exe = FileName(executablePath);
        var process = (processName ?? "").Trim().ToLowerInvariant();
        var name = (displayName ?? "").Trim().ToLowerInvariant();

        if (exe.Length == 0)
        {
            exe = process.Length > 0 ? process + ".exe" : "";
        }

        return exe switch
        {
            "msedge.exe" => AppMenuProfile.Edge,
            "brave.exe" => AppMenuProfile.Brave,
            "vivaldi.exe" => AppMenuProfile.Vivaldi,
            "opera.exe" or "launcher.exe" => AppMenuProfile.Opera,
            "chrome.exe" or "chromium.exe" => AppMenuProfile.Chrome,
            "explorer.exe" => AppMenuProfile.Explorer,
            "notepad.exe" => AppMenuProfile.Notepad,
            _ => ResolveByName(process, name),
        };
    }

    private static AppMenuProfile ResolveByName(string process, string name)
    {
        if (process is "msedge")
        {
            return AppMenuProfile.Edge;
        }

        if (process is "brave")
        {
            return AppMenuProfile.Brave;
        }

        if (process is "chrome" or "chromium")
        {
            return AppMenuProfile.Chrome;
        }

        if (process is "explorer")
        {
            return AppMenuProfile.Explorer;
        }

        if (process is "notepad" || name == "notepad")
        {
            return AppMenuProfile.Notepad;
        }

        return name switch
        {
            "microsoft edge" => AppMenuProfile.Edge,
            "brave" => AppMenuProfile.Brave,
            "google chrome" => AppMenuProfile.Chrome,
            "vivaldi" => AppMenuProfile.Vivaldi,
            "opera" => AppMenuProfile.Opera,
            _ => AppMenuProfile.Generic,
        };
    }

    private static string FileName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return "";
        }

        var trimmed = path.Trim().Trim('"').TrimEnd('\\', '/');
        var index = trimmed.LastIndexOfAny(['\\', '/']);
        return (index >= 0 ? trimmed[(index + 1)..] : trimmed).ToLowerInvariant();
    }
}
