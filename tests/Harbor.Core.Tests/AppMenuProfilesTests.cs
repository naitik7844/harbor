using Harbor.Core;

namespace Harbor.Core.Tests;

public class AppMenuProfilesTests
{
    [Theory]
    [InlineData(@"C:\Program Files\Google\Chrome\Application\chrome.exe", "chrome", AppMenuProfile.Chrome)]
    [InlineData(@"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", "msedge", AppMenuProfile.Edge)]
    [InlineData(@"C:\Program Files\BraveSoftware\Brave-Browser\Application\brave.exe", "brave", AppMenuProfile.Brave)]
    [InlineData(@"C:\Program Files\Vivaldi\Application\vivaldi.exe", "vivaldi", AppMenuProfile.Vivaldi)]
    [InlineData(@"C:\Program Files\Opera\opera.exe", "opera", AppMenuProfile.Opera)]
    [InlineData(@"C:\Windows\explorer.exe", "explorer", AppMenuProfile.Explorer)]
    [InlineData(@"C:\Windows\System32\notepad.exe", "notepad", AppMenuProfile.Notepad)]
    [InlineData(@"C:\Program Files\SomeApp\someapp.exe", "someapp", AppMenuProfile.Generic)]
    public void Executable_name_selects_the_profile(string path, string process, AppMenuProfile expected)
    {
        Assert.Equal(expected, AppMenuProfiles.Resolve(path, process, "SomeClass", "Some App"));
    }

    [Theory]
    [InlineData("", "chrome", "Chrome_WidgetWin_1", "New Tab - Google Chrome", AppMenuProfile.Chrome)]
    [InlineData("", "msedge", "Chrome_WidgetWin_1", "Microsoft Edge", AppMenuProfile.Edge)]
    [InlineData("", "explorer", "CabinetWClass", "Downloads", AppMenuProfile.Explorer)]
    [InlineData("", "notepad", "Notepad", "my.ini - Notepad", AppMenuProfile.Notepad)]
    [InlineData("", "Code", "Chrome_WidgetWin_1", "opencode - Visual Studio Code", AppMenuProfile.Generic)]
    public void Process_name_and_display_name_are_used_when_the_path_is_missing(string path, string process, string cls, string display, AppMenuProfile expected)
    {
        Assert.Equal(expected, AppMenuProfiles.Resolve(path, process, cls, display));
    }

    [Fact]
    public void Quoted_paths_and_trailing_spaces_are_tolerated()
    {
        Assert.Equal(
            AppMenuProfile.Notepad,
            AppMenuProfiles.Resolve("  \"C:\\Windows\\System32\\Notepad.exe\"  ", "", "", ""));
    }
}
