using Harbor.Core;

namespace Harbor.Core.Tests;

public class AppSearchTests
{
    private sealed record App(string Name);

    private static readonly App[] Apps =
    [
        new("File Explorer"),
        new("Microsoft Edge"),
        new("Google Chrome"),
        new("Windows Terminal"),
        new("Notepad"),
        new("Settings"),
        new("Snipping Tool"),
        new("Calculator"),
    ];

    [Fact]
    public void Empty_query_returns_all_sorted_by_name_and_limited()
    {
        var result = AppSearch.Rank(Apps, a => a.Name, "  ", limit: 3);
        Assert.Equal(["Calculator", "File Explorer", "Google Chrome"], result.Select(a => a.Name));
    }

    [Fact]
    public void Exact_match_ranks_first()
    {
        var result = AppSearch.Rank(Apps, a => a.Name, "notepad");
        Assert.Equal("Notepad", result[0].Name);
    }

    [Fact]
    public void Prefix_beats_contains_and_word_boundary_beats_mid_word()
    {
        var result = AppSearch.Rank(Apps, a => a.Name, "term");
        Assert.Equal("Windows Terminal", result[0].Name);

        var edge = AppSearch.Rank(Apps, a => a.Name, "edge");
        Assert.Equal("Microsoft Edge", edge[0].Name);

        Assert.True(AppSearch.ScoreToken("Windows Terminal", "term") > AppSearch.ScoreToken("Snipping Tool", "ping"));
    }

    [Fact]
    public void Multiple_tokens_must_all_match()
    {
        var result = AppSearch.Rank(Apps, a => a.Name, "windows term");
        Assert.Single(result);
        Assert.Equal("Windows Terminal", result[0].Name);
    }

    [Fact]
    public void Ordered_subsequence_matches_last()
    {
        Assert.True(AppSearch.IsSubsequence("Windows Terminal", "wtrm"));
        Assert.False(AppSearch.IsSubsequence("Windows Terminal", "mtrw"));
        var result = AppSearch.Rank(Apps, a => a.Name, "wtrm");
        Assert.Equal("Windows Terminal", result[0].Name);
    }

    [Fact]
    public void Unknown_query_returns_nothing_and_case_is_ignored()
    {
        Assert.Empty(AppSearch.Rank(Apps, a => a.Name, "zzzz"));
        Assert.Equal("Calculator", AppSearch.Rank(Apps, a => a.Name, "CALC")[0].Name);
    }

    [Fact]
    public void ScoreToken_rejects_empty_inputs()
    {
        Assert.Equal(0, AppSearch.ScoreToken("", "x"));
        Assert.Equal(0, AppSearch.ScoreToken("x", ""));
    }
}
