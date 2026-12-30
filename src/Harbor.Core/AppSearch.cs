namespace Harbor.Core;

/// <summary>Fuzzy ranking for the Launchpad search box. Pure and allocation-light.</summary>
public static class AppSearch
{
    public static IReadOnlyList<T> Rank<T>(
        IEnumerable<T> items,
        Func<T, string> nameSelector,
        string? query,
        int limit = 60)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(nameSelector);

        var all = items.ToList();
        var trimmed = (query ?? "").Trim();
        if (trimmed.Length == 0)
        {
            return all
                .OrderBy(nameSelector, StringComparer.OrdinalIgnoreCase)
                .Take(Math.Max(0, limit))
                .ToArray();
        }

        var tokens = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var scored = new List<(T Item, int Score, int Length)>();
        foreach (var item in all)
        {
            var name = nameSelector(item) ?? "";
            if (name.Length == 0)
            {
                continue;
            }

            var total = 0;
            var matchesAll = true;
            foreach (var token in tokens)
            {
                var score = ScoreToken(name, token);
                if (score <= 0)
                {
                    matchesAll = false;
                    break;
                }

                total += score;
            }

            if (matchesAll)
            {
                scored.Add((item, total, name.Length));
            }
        }

        return scored
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.Length)
            .ThenBy(s => nameSelector(s.Item), StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(0, limit))
            .Select(s => s.Item)
            .ToArray();
    }

    /// <summary>Score one query token against a name: 0 means no match.</summary>
    public static int ScoreToken(string name, string token)
    {
        if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(token))
        {
            return 0;
        }

        if (name.Equals(token, StringComparison.OrdinalIgnoreCase))
        {
            return 1000;
        }

        if (name.StartsWith(token, StringComparison.OrdinalIgnoreCase))
        {
            return 800;
        }

        var index = name.IndexOf(token, StringComparison.OrdinalIgnoreCase);
        if (index >= 0)
        {
            // Prefer matches at a word boundary ("windows term" → Windows Terminal).
            var boundary = index == 0 || !char.IsLetterOrDigit(name[index - 1]);
            return boundary ? 600 - Math.Min(index, 100) : 400 - Math.Min(index, 100);
        }

        // Ordered subsequence ("wtrm" → Windows Terminal) as a last resort.
        return IsSubsequence(name, token) ? 100 : 0;
    }

    public static bool IsSubsequence(string haystack, string needle)
    {
        var j = 0;
        for (var i = 0; i < haystack.Length && j < needle.Length; i++)
        {
            if (char.ToUpperInvariant(haystack[i]) == char.ToUpperInvariant(needle[j]))
            {
                j++;
            }
        }

        return j == needle.Length;
    }
}
