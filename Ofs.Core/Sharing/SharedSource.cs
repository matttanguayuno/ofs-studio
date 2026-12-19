using Ofs.Core.GitHub;
using Ofs.Core.Workspace;
using Ofs.Core.Yaml;

namespace Ofs.Core.Sharing;

/// <summary>
/// The files of one shared-source directory (SPEC §4.1) at one commit: its export manifest and its component folders,
/// keyed by path from that directory.
/// </summary>
public sealed class SharedSource
{
    public const string ManifestFile = "warp-factory-component-exports.yaml";

    /// <summary>The folders a shared source keeps its components in.</summary>
    private static readonly string[] s_folders = ["blueprints/", "workers/", "settings/", "runners/", "automations/", "scorers/", "routers/", "skills/", "stages/"];

    public SharedSource(string owner, string repo, string reference, string? commit, string? path, IReadOnlyDictionary<string, string> files)
    {
        Owner = owner;
        Repo = repo;
        Reference = reference;
        Commit = commit;
        Path = string.IsNullOrEmpty(path) ? null : path.Trim('/');
        Files = files.ToDictionary(kv => kv.Key, kv => FactoryFile.Normalize(kv.Value), StringComparer.Ordinal);
        if (Files.TryGetValue(ManifestFile, out var manifest)) Manifest = ParsedYaml.Parse(manifest, ManifestFile);
    }

    public string Owner { get; }

    public string Repo { get; }

    public string Slug => $"{Owner}/{Repo}";

    /// <summary>The branch, tag or commit the import asked for, or the default branch.</summary>
    public string Reference { get; }

    /// <summary>The commit the files were read from, when known.</summary>
    public string? Commit { get; }

    /// <summary>The shared-source directory inside the repository; null for the root.</summary>
    public string? Path { get; }

    /// <summary>Text files keyed by path from the shared-source directory.</summary>
    public IReadOnlyDictionary<string, string> Files { get; }

    /// <summary>The export manifest, if the source has one.</summary>
    public ParsedYaml? Manifest { get; }

    /// <summary>The manifest's <c>displayName</c>, else the repository.</summary>
    public string Title => Manifest?.Root.Str("displayName") ?? (Path is null ? Slug : $"{Slug}/{Path}");

    /// <summary>The bundle names the manifest declares.</summary>
    public IEnumerable<string> BundleNames => Manifest?.Root.Entries("bundles").Select(e => e.Key) ?? [];

    /// <summary>The components of one kind a bundle lists; null when the manifest has no such bundle.</summary>
    public IReadOnlyList<string>? Bundle(string name, string kind) =>
        Manifest?.Root.Get("bundles").Get(name) is { } b ? b.StrList(kind) : null;

    /// <summary>A file of the source on github.com.</summary>
    public string WebUrl(string sourcePath) =>
        $"https://github.com/{Slug}/blob/{Commit ?? Reference}/{(Path is null ? "" : Path + "/")}{sourcePath}";

    /// <summary>The source's folder on github.com.</summary>
    public string HomeUrl => Path is null && Commit is null ? $"https://github.com/{Slug}" : $"https://github.com/{Slug}/tree/{Commit ?? Reference}/{Path}";

    /// <summary>
    /// Reads a shared source from GitHub: at most three API requests (repository, commit, file list), then the files
    /// from raw.githubusercontent.com. A ref that is already a commit id saves two requests.
    /// </summary>
    public static async Task<SharedSource> LoadAsync(GitHubClient client, string owner, string repo, string? reference = null, string? path = null,
        CancellationToken ct = default)
    {
        if (reference is null)
        {
            var info = await client.GetRepositoryAsync(owner, repo, ct);
            owner = info.Owner;
            repo = info.Name;
            reference = info.DefaultBranch;
        }

        var commit = System.Text.RegularExpressions.Regex.IsMatch(reference, "^[0-9a-f]{40}$")
            ? reference
            : await client.ResolveCommitAsync(owner, repo, reference, ct);
        var tree = await client.GetTreeAsync(owner, repo, commit, ct);
        var prefix = string.IsNullOrEmpty(path) ? "" : path.Trim('/') + "/";
        var files = await client.GetTextFilesAsync(owner, repo, tree, p =>
        {
            if (!p.StartsWith(prefix, StringComparison.Ordinal)) return false;
            var rel = p[prefix.Length..];
            return rel == ManifestFile || s_folders.Any(f => rel.StartsWith(f, StringComparison.Ordinal));
        }, ct);
        if (prefix.Length > 0 && !tree.Files.Any(f => f.Path.StartsWith(prefix, StringComparison.Ordinal)))
            throw new GitHubException($"{owner}/{repo} has no folder '{path}'.");
        return new SharedSource(owner, repo, reference, commit, path,
            files.ToDictionary(kv => kv.Key[prefix.Length..], kv => kv.Value, StringComparer.Ordinal));
    }
}
