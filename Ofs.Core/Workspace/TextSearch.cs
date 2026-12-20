namespace Ofs.Core.Workspace;

/// <summary>A line of a file that contains the searched text: its 1-based number and its text, trimmed.</summary>
public sealed record TextMatch(FactoryFile File, int Line, string Text);

/// <summary>
/// What a text search found: the lines listed (at most <see cref="TextSearch.MaxLines"/>), and how many lines and files
/// matched in all.
/// </summary>
public sealed record TextSearchResult(IReadOnlyList<TextMatch> Matches, int LineCount, int FileCount)
{
    public static TextSearchResult None { get; } = new([], 0, 0);

    public bool IsEmpty => LineCount == 0;

    /// <summary>More lines matched than are listed.</summary>
    public bool IsTruncated => LineCount > Matches.Count;

    /// <summary>"4 lines in 3 files", or "1 line in 1 file".</summary>
    public string Summary => TextSearch.Summary(LineCount, FileCount);
}

/// <summary>Finds the lines of the factory's own files (not borrowed ones) that contain some text, ignoring case.</summary>
public static class TextSearch
{
    /// <summary>Shorter text is not searched inside files: it would match almost every line.</summary>
    public const int MinLength = 2;

    public const int MaxLines = 100;

    public static string Summary(int lines, int files) =>
        $"{lines} line{(lines == 1 ? "" : "s")} in {files} file{(files == 1 ? "" : "s")}";

    /// <summary>
    /// Searches the files' current text (unsaved edits included), in path order, and lists at most
    /// <paramref name="maxLines"/> lines; the counts cover every match.
    /// </summary>
    public static TextSearchResult Find(IEnumerable<FactoryFile> files, string query, int maxLines = MaxLines)
    {
        query = query.Trim();
        if (query.Length < MinLength) return TextSearchResult.None;

        var matches = new List<TextMatch>();
        int lineCount = 0, fileCount = 0;
        foreach (var file in files.Where(f => !f.IsBorrowed).OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            var found = false;
            var lines = file.Text.Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (!lines[i].Contains(query, StringComparison.OrdinalIgnoreCase)) continue;
                found = true;
                lineCount++;
                if (matches.Count < maxLines) matches.Add(new TextMatch(file, i + 1, lines[i].Trim()));
            }

            if (found) fileCount++;
        }

        return new TextSearchResult(matches, lineCount, fileCount);
    }
}
