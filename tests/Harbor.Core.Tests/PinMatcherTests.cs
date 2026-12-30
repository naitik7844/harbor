using Harbor.Core;

namespace Harbor.Core.Tests;

public class PinMatcherTests
{
    private static AppWindowGroup Group(string key, string displayName, params string[] titles)
        => new()
        {
            Key = key,
            DisplayName = displayName,
            Windows = titles.Select((t, i) => new WindowInfo
            {
                Handle = i + 1,
                ProcessId = 100 + i,
                Title = t,
                ExecutablePath = key.StartsWith(@"c:\", StringComparison.Ordinal) ? key : "",
                ProcessName = displayName,
                IsVisible = true,
            }).ToArray(),
        };

    private static PinnedApp Pin(string name, string target, string? icon = null)
        => new() { Name = name, TargetPath = target, IconPath = icon };

    [Fact]
    public void Exact_executable_key_wins()
    {
        var pin = Pin("Chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe");
        var groups = new[]
        {
            Group(@"c:\program files\google\chrome\application\chrome.exe", "chrome", "New Tab"),
            Group(@"c:\program files\mozilla firefox\firefox.exe", "firefox", "Mozilla Firefox"),
        };

        var match = PinMatcher.FindGroup(pin, groups);

        Assert.Same(groups[0], match);
    }

    [Fact]
    public void Packaged_app_with_the_same_image_name_matches_by_basename()
    {
        // Classic Notepad shortcut points at the System32 alias; Store Notepad runs from WindowsApps.
        var pin = Pin("Notepad", @"C:\Windows\System32\notepad.exe");
        var storeNotepad = Group(@"c:\program files\windowsapps\microsoft.windowsnotepad_11.0_x64__8wekyb3d8bbwe\notepad\notepad.exe", "Notepad", "my.ini - Notepad");
        var groups = new[]
        {
            Group(@"c:\program files\bravesoftware\brave-browser\application\brave.exe", "brave", "YouTube"),
            storeNotepad,
        };

        var match = PinMatcher.FindGroup(pin, groups);

        Assert.Same(storeNotepad, match);
    }

    [Fact]
    public void Exact_match_is_preferred_over_a_basename_match()
    {
        var pin = Pin("Notepad", @"C:\Windows\System32\notepad.exe");
        var classic = Group(@"c:\windows\system32\notepad.exe", "notepad", "Untitled - Notepad");
        var store = Group(@"c:\program files\windowsapps\microsoft.windowsnotepad_11.0\notepad\notepad.exe", "Notepad", "notes.txt - Notepad");

        var match = PinMatcher.FindGroup(pin, [store, classic]);

        Assert.Same(classic, match);
    }

    [Fact]
    public void Basename_fallback_skips_groups_already_claimed_by_another_pin()
    {
        var pin = Pin("Notepad", @"C:\Windows\System32\notepad.exe");
        var store = Group(@"c:\program files\windowsapps\microsoft.windowsnotepad_11.0\notepad\notepad.exe", "Notepad", "notes.txt - Notepad");
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { store.Key };

        Assert.Null(PinMatcher.FindGroup(pin, [store], claimed));
        Assert.Same(store, PinMatcher.FindGroup(pin, [store]));
    }

    [Fact]
    public void Framed_uwp_app_matches_by_pin_name()
    {
        var pin = Pin("Settings", "ms-settings:", @"C:\Windows\ImmersiveControlPanel\SystemSettings.exe");
        var settings = Group("frame:settings", "Settings", "Settings");
        var calculator = Group("frame:calculator", "Calculator", "Calculator");

        var match = PinMatcher.FindGroup(pin, [calculator, settings]);

        Assert.Same(settings, match);
    }

    [Fact]
    public void Win32_groups_are_never_matched_by_display_name_alone()
    {
        // A plain Win32 executable group must not be claimed by an unrelated pin that merely
        // shares the app's display name.
        var chrome = Group(@"c:\program files\google\chrome\application\chrome.exe", "chrome", "New Tab");
        var otherPin = Pin("chrome", @"C:\Program Files\Other\other.exe");

        Assert.Null(PinMatcher.FindGroup(otherPin, [chrome]));
    }

    [Fact]
    public void Claimed_frame_group_is_skipped()
    {
        var pin = Pin("Calculator", @"C:\Windows\System32\calc.exe");
        var calculator = Group("frame:calculator", "Calculator", "Calculator");
        var claimed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { calculator.Key };

        Assert.Null(PinMatcher.FindGroup(pin, [calculator], claimed));
        Assert.Same(calculator, PinMatcher.FindGroup(pin, [calculator]));
    }

    [Fact]
    public void Framed_app_does_not_match_when_the_name_differs()
    {
        var pin = Pin("Calculator", @"C:\Windows\System32\calc.exe");
        var settings = Group("frame:settings", "Settings", "Settings");

        Assert.Null(PinMatcher.FindGroup(pin, [settings]));
    }

    [Fact]
    public void Pin_with_no_matching_group_returns_null()
    {
        var pin = Pin("Paint", @"C:\Windows\System32\mspaint.exe");
        var groups = new[] { Group(@"c:\windows\system32\notepad.exe", "notepad", "Untitled") };

        Assert.Null(PinMatcher.FindGroup(pin, groups));
        Assert.Null(PinMatcher.FindGroup(pin, []));
    }
}
