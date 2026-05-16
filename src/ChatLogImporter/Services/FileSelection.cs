using System.Text.RegularExpressions;

namespace ChatLogImporter.Services;

/// <summary>
/// Resolves CLI file selectors (literal names or simple globs) against a candidate file list.
/// </summary>
public static class FileSelection
{
    public static bool IsGlobPattern(string selector) =>
        selector.Contains('*') || selector.Contains('?');

    public static Regex BuildGlobRegex(string glob)
    {
        var escaped = Regex.Escape(glob)
            .Replace("\\*", ".*")
            .Replace("\\?", ".");
        return new Regex($"^{escaped}$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    }

    /// <summary>
    /// Resolves selectors to a set of file names. Returns errors for unmatched literal selectors.
    /// </summary>
    public static FileSelectionResult Resolve(
        IReadOnlyList<string> allFileNames,
        IReadOnlyList<string> selectors,
        StringComparer nameComparer)
    {
        var result = new FileSelectionResult();
        var selected = new HashSet<string>(nameComparer);

        foreach (var selector in selectors)
        {
            if (IsGlobPattern(selector))
            {
                var matcher = BuildGlobRegex(selector);
                foreach (var name in allFileNames.Where(f => matcher.IsMatch(f)))
                    selected.Add(name);
                continue;
            }

            if (!allFileNames.Any(f => nameComparer.Equals(f, selector)))
            {
                result.Errors.Add($"Selector '{selector}' did not match any file.");
                continue;
            }

            selected.Add(selector);
        }

        result.SelectedFileNames = selected;
        return result;
    }
}

public sealed class FileSelectionResult
{
    public HashSet<string> SelectedFileNames { get; set; } = [];

    public List<string> Errors { get; } = [];
}
