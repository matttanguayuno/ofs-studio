namespace Ofs.Core.Workspace;

/// <summary>One line of a factory's own file that contains a text search query.</summary>
public sealed record FactoryTextMatch(FactoryFile File, int Line, string Text);

/// <summary>The complete count and first displayable matches of a factory text search.</summary>
public sealed class FactoryTextSearchResult(IReadOnlyList<FactoryTextMatch> matches, int lineCount, int fileCount)
{
    public IReadOnlyList<FactoryTextMatch> Matches { get; } = matches;

    /// <summary>All matching lines, including lines beyond <see cref="Matches"/>.</summary>
    public int LineCount { get; } = lineCount;

    /// <summary>Files containing at least one matching line, including files beyond the display limit.</summary>
    public int FileCount { get; } = fileCount;

    public bool IsTruncated => LineCount > Matches.Count;
}

/// <summary>Searches the current in-memory text of a factory's own files, one line at a time.</summary>
public static class FactoryTextSearch
{
    public static FactoryTextSearchResult Find(IEnumerable<FactoryFile> files, string query, int maxMatches = 100)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxMatches);
        if (string.IsNullOrWhiteSpace(query)) return new FactoryTextSearchResult([], 0, 0);

        var matches = new List<FactoryTextMatch>();
        var matchingFiles = new HashSet<FactoryFile>();
        var lineCount = 0;
        foreach (var file in files.Where(f => !f.IsBorrowed))
        {
            var lines = file.Text.Split('\n');
            for (var index = 0; index < lines.Length; index++)
            {
                if (!lines[index].Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                lineCount++;
                matchingFiles.Add(file);
                if (matches.Count < maxMatches) matches.Add(new FactoryTextMatch(file, index + 1, lines[index].Trim()));
            }
        }

        return new FactoryTextSearchResult(matches, lineCount, matchingFiles.Count);
    }
}
