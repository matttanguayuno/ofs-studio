namespace Ofs.Core.Workspace;

/// <summary>One text file of a Factory tree held in memory. Text is normalized to LF line endings.</summary>
public sealed class FactoryFile
{
    private string _text;

    public FactoryFile(string path, string text, bool isNew = false)
        : this(path, text, isNew, null, null)
    {
    }

    private FactoryFile(string path, string text, bool isNew, string? borrowedFrom, string? sourcePath)
    {
        Path = path.Replace('\\', '/').TrimStart('/');
        _text = Normalize(text);
        SavedText = isNew ? null : _text;
        BorrowedFrom = borrowedFrom;
        SourcePath = sourcePath ?? Path;
        var c = FactoryLayout.Classify(SourcePath);
        Kind = c.Kind;
        Name = c.Name;
        Group = c.Group;
    }

    /// <summary>
    /// A read-only file of a shared source that the factory borrows through <c>imports/&lt;alias&gt;.yaml</c>. Its path is
    /// <c>@&lt;alias&gt;/&lt;path in the source&gt;</c>, so it never collides with the factory's own files, and it is classified by
    /// its path in the source.
    /// </summary>
    public static FactoryFile Borrowed(string alias, string sourcePath, string text) =>
        new($"@{alias}/{sourcePath}", text, false, alias, sourcePath.Replace('\\', '/').TrimStart('/'));

    public string Path { get; }

    /// <summary>The import alias a borrowed file comes from; null for the factory's own files.</summary>
    public string? BorrowedFrom { get; }

    public bool IsBorrowed => BorrowedFrom is not null;

    /// <summary>The path inside the shared source for a borrowed file; otherwise <see cref="Path"/>.</summary>
    public string SourcePath { get; }

    public FileKind Kind { get; }

    /// <summary>Path-derived identity (worker name, runner name, scorer slug, import alias...).</summary>
    public string? Name { get; }

    /// <summary>Owning worker for worker skills, owning suite for benchmark tasks.</summary>
    public string? Group { get; }

    public string FileName => Path[(Path.LastIndexOf('/') + 1)..];

    public string Text
    {
        get => _text;
        set => _text = Normalize(value);
    }

    /// <summary>Text as last loaded or saved; null when the file was never saved.</summary>
    public string? SavedText { get; private set; }

    public bool IsDirty => SavedText != _text;

    public void MarkSaved() => SavedText = _text;

    public static string Normalize(string text) => text.Contains('\r') ? text.Replace("\r\n", "\n").Replace('\r', '\n') : text;

    public override string ToString() => Path;
}
