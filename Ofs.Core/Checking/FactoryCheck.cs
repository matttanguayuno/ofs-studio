using Ofs.Core.Compare;
using Ofs.Core.Sharing;
using Ofs.Core.Workspace;

namespace Ofs.Core.Checking;

/// <summary>One factory of a repository, checked, and compared with the version it replaces when there is one.</summary>
public sealed class CheckedFactory
{
    internal CheckedFactory(string folder, AnalysisResult? after, AnalysisResult? before, FactoryComparison? comparison)
    {
        Folder = folder;
        After = after;
        Before = before;
        Comparison = comparison;
    }

    /// <summary>The factory's folder, relative to the repository root, with forward slashes ("" for the root).</summary>
    public string Folder { get; }

    /// <summary>The factory as it is now; null when it was removed.</summary>
    public AnalysisResult? After { get; }

    /// <summary>The factory as it was; null when it is new, or when there was nothing to compare with.</summary>
    public AnalysisResult? Before { get; }

    /// <summary>What changed; null unless both versions exist.</summary>
    public FactoryComparison? Comparison { get; }

    public string Name => (After ?? Before)!.Model.Name;

    /// <summary>The folder as people read it: "the repository root" for "".</summary>
    public string Where => Folder.Length == 0 ? "the repository root" : Folder;

    public bool IsRemoved => After is null;

    /// <summary>New in this change (only known when there was a version to compare with).</summary>
    public bool IsNew { get; internal init; }

    public bool HasChanges => IsNew || IsRemoved || Comparison is { IsEmpty: false };

    /// <summary>Problems in the factory as it is now, borrowed files included.</summary>
    public IReadOnlyList<Diagnostic> Problems => After?.Diagnostics ?? [];

    public int ErrorCount => After?.ErrorCount ?? 0;

    public int WarningCount => After?.WarningCount ?? 0;

    /// <summary>A path of the factory relative to the repository root; null for a borrowed file, which isn't in it.</summary>
    public string? RepoPath(string? factoryPath)
    {
        if (factoryPath is null || factoryPath.StartsWith('@')) return null;
        return Folder.Length == 0 ? factoryPath : $"{Folder}/{factoryPath}";
    }
}

/// <summary>
/// Finds the factories of a repository and checks each one with <see cref="FactoryAnalyzer"/>: every file against
/// the spec's schemas, plus the rules that span files. Given the repository as it was (the base of a pull request),
/// it also says what changed.
/// </summary>
public static class FactoryChecker
{
    /// <summary>
    /// Folders under <paramref name="searchPath"/> (relative to <paramref name="repoRoot"/>) that hold a factory.yaml,
    /// relative to the repository root, shallowest first. Folders such as .git, node_modules, bin and obj are skipped.
    /// </summary>
    public static IReadOnlyList<string> FindFactories(string repoRoot, string searchPath = ".")
    {
        var root = Path.GetFullPath(repoRoot);
        var start = Path.GetFullPath(Path.Combine(root, searchPath));
        var found = new List<string>();
        if (!Directory.Exists(start)) return found;
        Walk(new DirectoryInfo(start));
        return found
            .OrderBy(f => f.Length == 0 ? 0 : f.Count(c => c == '/') + 1)
            .ThenBy(f => f, StringComparer.Ordinal)
            .ToList();

        void Walk(DirectoryInfo dir)
        {
            if (File.Exists(Path.Combine(dir.FullName, "factory.yaml"))) found.Add(Relative(root, dir.FullName));
            foreach (var d in dir.EnumerateDirectories())
            {
                if (FactoryLayout.IsIgnoredDirectory(d.Name) || d.Name.StartsWith('.') || d.LinkTarget is not null) continue;
                Walk(d);
            }
        }
    }

    /// <summary>
    /// Checks the factories found under each of <paramref name="searchPaths"/>. With <paramref name="baseRoot"/>,
    /// factories found there (and gone now) are reported as removed, and every factory is compared with its old
    /// version. <paramref name="borrow"/> reads borrowed parts (imports); without it they are left unread.
    /// </summary>
    public static async Task<IReadOnlyList<CheckedFactory>> CheckAsync(string repoRoot, IEnumerable<string> searchPaths, string? baseRoot = null,
        Func<ImportSpec, CancellationToken, Task<SharedSource>>? borrow = null, CancellationToken ct = default)
    {
        var paths = searchPaths.DefaultIfEmpty(".").ToList();
        var folders = paths.SelectMany(p => FindFactories(repoRoot, p));
        if (baseRoot is not null) folders = folders.Concat(paths.SelectMany(p => FindFactories(baseRoot, p)));
        var result = new List<CheckedFactory>();
        foreach (var folder in folders.Distinct(StringComparer.Ordinal).OrderBy(f => f.Length == 0 ? 0 : f.Count(c => c == '/') + 1).ThenBy(f => f, StringComparer.Ordinal))
        {
            result.Add(await CheckOneAsync(repoRoot, folder, baseRoot, borrow, ct));
        }

        return result;
    }

    /// <summary>Checks the factory in <paramref name="folder"/> (relative to the repository root).</summary>
    public static async Task<CheckedFactory> CheckOneAsync(string repoRoot, string folder, string? baseRoot = null,
        Func<ImportSpec, CancellationToken, Task<SharedSource>>? borrow = null, CancellationToken ct = default)
    {
        var after = await LoadAsync(repoRoot, folder, borrow, ct);
        var before = baseRoot is null ? null : await LoadAsync(baseRoot, folder, borrow, ct);
        var comparison = before is not null && after is not null ? FactoryComparison.Compare(before.Model, after.Model) : null;
        return new CheckedFactory(folder, after, before, comparison) { IsNew = baseRoot is not null && before is null };
    }

    private static async Task<AnalysisResult?> LoadAsync(string root, string folder, Func<ImportSpec, CancellationToken, Task<SharedSource>>? borrow, CancellationToken ct)
    {
        var dir = Path.Combine(root, folder);
        if (!File.Exists(Path.Combine(dir, "factory.yaml"))) return null;
        var ws = FactoryWorkspace.LoadDirectory(dir);
        if (folder.Length > 0) ws.DisplayName = folder[(folder.LastIndexOf('/') + 1)..];
        if (borrow is not null && SharedParts.HasImports(ws)) ws.Shared = await SharedParts.LoadAsync(ws, borrow, ct);
        return FactoryAnalyzer.Analyze(ws);
    }

    private static string Relative(string root, string dir)
    {
        var rel = Path.GetRelativePath(root, dir).Replace('\\', '/');
        return rel == "." ? "" : rel;
    }
}
