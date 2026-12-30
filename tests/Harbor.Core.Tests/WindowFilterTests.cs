using Harbor.Core;

namespace Harbor.Core.Tests;

public class WindowFilterTests
{
    private static WindowInfo Window(
        int pid = 100,
        string title = "Document",
        string className = "Notepad",
        string exe = @"C:\Apps\app.exe",
        string processName = "App",
        bool visible = true,
        bool cloaked = false,
        bool tool = false,
        bool owner = false,
        bool minimized = false,
        bool active = false,
        nint handle = 1,
        double width = 800,
        double height = 600)
        => new()
        {
            Handle = handle,
            ProcessId = pid,
            Title = title,
            ClassName = className,
            ExecutablePath = exe,
            ProcessName = processName,
            IsVisible = visible,
            IsCloaked = cloaked,
            IsToolWindow = tool,
            HasOwner = owner,
            IsMinimized = minimized,
            IsActive = active,
            Bounds = new PixelRect(0, 0, width, height),
        };

    [Fact]
    public void Normal_window_is_dockable()
    {
        Assert.True(WindowFilter.IsDockable(Window(), ownProcessId: 999));
    }

    [Theory]
    [InlineData("invisible")]
    [InlineData("cloaked")]
    [InlineData("tool")]
    [InlineData("owned")]
    [InlineData("untitled")]
    [InlineData("blank-title")]
    [InlineData("shell-class")]
    [InlineData("own-process")]
    [InlineData("zero-size")]
    [InlineData("bad-pid")]
    public void Excluded_windows_are_not_dockable(string scenario)
    {
        var own = 999;
        var w = scenario switch
        {
            "invisible" => Window(visible: false),
            "cloaked" => Window(cloaked: true),
            "tool" => Window(tool: true),
            "owned" => Window(owner: true),
            "untitled" => Window(title: ""),
            "blank-title" => Window(title: "   "),
            "shell-class" => Window(className: "Shell_TrayWnd"),
            "own-process" => Window(pid: own),
            "zero-size" => Window(width: 0, height: 0),
            "bad-pid" => Window(pid: 0),
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };

        Assert.False(WindowFilter.IsDockable(w, own));
    }

    [Fact]
    public void Minimized_window_with_empty_bounds_is_still_dockable()
    {
        Assert.True(WindowFilter.IsDockable(Window(minimized: true, width: 0, height: 0), 999));
    }

    [Fact]
    public void Group_splits_apps_by_executable_and_marks_active_window_first()
    {
        var windows = new[]
        {
            Window(handle: 1, title: "Zeta", exe: @"C:\Apps\z.exe", processName: "Zeta"),
            Window(handle: 3, title: "Alpha", exe: @"C:\Apps\a.exe", processName: "Alpha", active: true),
            Window(handle: 2, title: "Beta", exe: @"C:\APPS\Z.EXE", processName: "Zeta"),
            Window(handle: 4, title: "Hidden", exe: @"C:\Apps\h.exe", visible: false),
        };

        var groups = WindowFilter.Group(windows, ownProcessId: 999);

        Assert.Equal(2, groups.Count);
        var zeta = groups.Single(g => g.Key.EndsWith("z.exe"));
        Assert.Equal(2, zeta.Windows.Count);
        Assert.Equal("Zeta", zeta.DisplayName);
        Assert.Null(zeta.ActiveWindow);

        var alpha = groups.Single(g => g.Key.EndsWith("a.exe"));
        Assert.Equal(3, alpha.Windows[0].Handle);
        Assert.NotNull(alpha.ActiveWindow);
    }

    [Fact]
    public void Group_falls_back_to_process_name_when_executable_is_unknown()
    {
        var windows = new[]
        {
            Window(handle: 10, exe: "", processName: "Mystery"),
            Window(handle: 11, exe: "", processName: "mystery"),
            Window(handle: 12, exe: "", processName: ""),
        };

        var groups = WindowFilter.Group(windows, 999);

        Assert.Equal(2, groups.Count);
        Assert.Contains(groups, g => g.Key == "proc:mystery" && g.Windows.Count == 2);
        Assert.Contains(groups, g => g.Key == "pid:100" && g.Windows.Count == 1);
    }

    [Fact]
    public void Group_returns_empty_when_nothing_is_dockable()
    {
        Assert.Empty(WindowFilter.Group([Window(visible: false), Window(tool: true)], 999));
    }

    [Fact]
    public void Group_splits_ApplicationFrameHost_windows_by_title()
    {
        var windows = new[]
        {
            Window(handle: 1, title: "Settings", className: "ApplicationFrameWindow", exe: @"C:\Windows\System32\ApplicationFrameHost.exe", processName: "ApplicationFrameHost"),
            Window(handle: 2, title: "Calculator", className: "ApplicationFrameWindow", exe: @"C:\WINDOWS\system32\applicationframehost.exe", processName: "ApplicationFrameHost", pid: 101),
            Window(handle: 3, title: "Settings", className: "ApplicationFrameWindow", exe: @"C:\Windows\System32\ApplicationFrameHost.exe", processName: "ApplicationFrameHost", pid: 102),
        };

        var groups = WindowFilter.Group(windows, 999);

        Assert.Equal(2, groups.Count);
        var settings = groups.Single(g => g.Key == "frame:settings");
        Assert.Equal("Settings", settings.DisplayName);
        Assert.Equal(2, settings.Windows.Count);
        var calculator = groups.Single(g => g.Key == "frame:calculator");
        Assert.Equal("Calculator", calculator.DisplayName);
        Assert.True(WindowFilter.IsFrameKey(settings.Key));
        Assert.False(WindowFilter.IsFrameKey(@"c:\windows\system32\applicationframehost.exe"));
        Assert.True(WindowFilter.IsFrameHostPath(@"C:\Windows\System32\ApplicationFrameHost.exe"));
        Assert.True(WindowFilter.IsFrameHostPath(@"""C:\WINDOWS\System32\ApplicationFrameHost.exe"""));
        Assert.False(WindowFilter.IsFrameHostPath(@"C:\Apps\Notepad.exe"));
        Assert.False(WindowFilter.IsFrameHostPath(""));
    }
}
