namespace Ofs.Core;

public enum Severity
{
    Error,
    Warning,
    Info,
}

/// <summary>A problem found in a Factory tree, located by file and 1-based line/column.</summary>
public sealed record Diagnostic(
    Severity Severity,
    string Code,
    string Message,
    string? FilePath,
    int Line = 0,
    int Column = 0,
    string Source = "spec")
{
    public string Location => FilePath is null ? "" : Line > 0 ? $"{FilePath}:{Line}" : FilePath;

    public override string ToString() => $"{Severity} {Code} {Location}: {Message}";
}
