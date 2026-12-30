using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Harbor.Core.Tests;

public class WorkflowPinningTests
{
    private static readonly Regex UsesPattern = new(@"^\s*-?\s*uses:\s*([^\s#]+)", RegexOptions.Multiline);
    private static readonly Regex FullCommitSha = new("^[0-9a-f]{40}$", RegexOptions.CultureInvariant);

    [Fact]
    public void Every_third_party_action_is_pinned_to_a_full_length_commit_sha()
    {
        var repoRoot = RepoRoot();
        var workflowDir = Path.Combine(repoRoot, ".github", "workflows");
        Assert.True(Directory.Exists(workflowDir), $"Workflow directory not found: {workflowDir}");

        var workflows = Directory.GetFiles(workflowDir, "*.yml")
            .Concat(Directory.GetFiles(workflowDir, "*.yaml"))
            .ToList();
        Assert.NotEmpty(workflows);

        var unpinned = new List<string>();
        foreach (var file in workflows)
        {
            var text = File.ReadAllText(file);
            foreach (Match match in UsesPattern.Matches(text))
            {
                var action = match.Groups[1].Value.Trim('"', '\'');
                if (action.StartsWith("./", StringComparison.Ordinal)
                    || action.StartsWith("docker://", StringComparison.Ordinal))
                {
                    continue;
                }

                var separator = action.LastIndexOf('@');
                if (separator <= 0 || separator == action.Length - 1)
                {
                    unpinned.Add($"{Path.GetFileName(file)}: {action} (missing @ref)");
                    continue;
                }

                var reference = action[(separator + 1)..];
                if (!FullCommitSha.IsMatch(reference))
                {
                    unpinned.Add($"{Path.GetFileName(file)}: {action}");
                }
            }
        }

        Assert.True(unpinned.Count == 0, "Unpinned workflow actions:\n" + string.Join("\n", unpinned));
    }

    private static string RepoRoot([CallerFilePath] string sourceFile = "")
    {
        var testDirectory = Path.GetDirectoryName(sourceFile)!;
        return Path.GetFullPath(Path.Combine(testDirectory, "..", ".."));
    }
}
