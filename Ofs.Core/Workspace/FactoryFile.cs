namespace Ofs.Core.Workspace;

/// <summary>One text file of a Factory tree held in memory. Text is normalized to LF line endings.</summary>
public sealed class FactoryFile
{
    private string _text;

    public FactoryFile(string path, string text, bool isNew = false)
    {
        Path = path.Replace('\\', '/').TrimStart('/');
        _text = Normalize(text);
        SavedText = isNew ? null : _text;
        var c = FactoryLayout.Classify(Path);
        Kind = c.Kind;
        Name = c.Name;
        Group = c.Group;
    }

    public string Path { get; }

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
