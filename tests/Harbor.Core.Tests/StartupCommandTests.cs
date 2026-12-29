using Harbor.Core;

namespace Harbor.Core.Tests;

public class StartupCommandTests
{
    private const string Exe = @"C:\Users\gupta\AppData\Local\Harbor\Harbor.exe";

    [Fact]
    public void Format_wraps_the_full_path_in_quotes()
    {
        Assert.Equal("\"" + Exe + "\"", StartupCommand.Format(Exe));
    }

    [Fact]
    public void Format_trims_whitespace_and_existing_quotes()
    {
        Assert.Equal("\"" + Exe + "\"", StartupCommand.Format("  \"" + Exe + "\"  "));
    }

    [Fact]
    public void Format_expands_environment_variables()
    {
        var path = @"%LOCALAPPDATA%\Harbor\Harbor.exe";
        var expected = "\"" + Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Harbor", "Harbor.exe") + "\"";
        Assert.Equal(expected, StartupCommand.Format(path), ignoreCase: true);
    }

    [Fact]
    public void Format_rejects_an_empty_path()
    {
        Assert.Throws<ArgumentException>(() => StartupCommand.Format(" "));
    }

    [Theory]
    [InlineData("\"C:\\Apps\\Harbor.exe\"", "C:\\Apps\\Harbor.exe")]
    [InlineData("\"C:\\Apps With Spaces\\Harbor.exe\" --flag", "C:\\Apps With Spaces\\Harbor.exe")]
    [InlineData("C:\\Apps\\Harbor.exe", "C:\\Apps\\Harbor.exe")]
    [InlineData("C:\\Apps\\Harbor.exe --flag", "C:\\Apps\\Harbor.exe")]
    public void ExecutableFrom_extracts_the_program(string command, string expected)
    {
        Assert.Equal(expected, StartupCommand.ExecutableFrom(command));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"")]
    [InlineData("\"\"")]
    public void ExecutableFrom_returns_null_for_empty_or_malformed_commands(string? command)
    {
        Assert.Null(StartupCommand.ExecutableFrom(command));
    }

    [Fact]
    public void Matches_accepts_the_same_path_in_any_case_or_quoting()
    {
        Assert.True(StartupCommand.Matches("\"" + Exe + "\"", Exe));
        Assert.True(StartupCommand.Matches(Exe, Exe));
        Assert.True(StartupCommand.Matches(Exe, Exe.ToLowerInvariant()));
        Assert.True(StartupCommand.Matches("\"" + Exe.ToUpperInvariant() + "\"", Exe));
    }

    [Fact]
    public void Matches_rejects_arguments_different_paths_and_missing_values()
    {
        Assert.False(StartupCommand.Matches("\"" + Exe + "\" --minimized", Exe));
        Assert.False(StartupCommand.Matches(Exe, @"C:\Apps\Other\Harbor.exe"));
        Assert.False(StartupCommand.Matches(null, Exe));
        Assert.False(StartupCommand.Matches("", Exe));
    }
}
