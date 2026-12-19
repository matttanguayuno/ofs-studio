using Ofs.Core.Workspace;

namespace Ofs.Core.GitHub;

/// <summary>One open repository: its branches, and the file lists already read (by commit).</summary>
public sealed class GitHubSource
{
    private readonly Dictionary<string, GitHubTree> _trees = new(StringComparer.Ordinal);

    private GitHubSource(GitHubClient client, GitHubRepoInfo repo, IReadOnlyList<GitHubBranch> branches)
    {
        Client = client;
        Repo = repo;
        Branches = branches;
    }

    public GitHubClient Client { get; }

    public GitHubRepoInfo Repo { get; }

    public string Slug => $"{Repo.Owner}/{Repo.Name}";

    /// <summary>Branches, the default one first, then by name.</summary>
    public IReadOnlyList<GitHubBranch> Branches { get; private set; }

    public static async Task<GitHubSource> OpenAsync(GitHubClient client, string owner, string repo, CancellationToken ct = default)
    {
        var info = await client.GetRepositoryAsync(owner, repo, ct);
        var branches = await client.GetBranchesAsync(info.Owner, info.Name, ct);
        return new GitHubSource(client, info, Sort(branches, info.DefaultBranch));
    }

    private static List<GitHubBranch> Sort(IEnumerable<GitHubBranch> branches, string defaultBranch) =>
        branches.OrderBy(b => b.Name == defaultBranch ? 0 : 1).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Re-reads the branch list (after someone pushed a new branch).</summary>
    public async Task RefreshBranchesAsync(CancellationToken ct = default) =>
        Branches = Sort(await Client.GetBranchesAsync(Repo.Owner, Repo.Name, ct), Repo.DefaultBranch);

    /// <summary>
    /// Splits <c>branch/with/slashes/folder/path</c> from a /tree/ link: the longest branch name that starts it wins.
    /// Falls back to the first segment (a tag or a commit id).
    /// </summary>
    public (string Ref, string Path) SplitRefAndPath(string refAndPath)
    {
        var text = refAndPath.Trim('/');
        var match = Branches.Select(b => b.Name)
            .Where(n => text == n || text.StartsWith(n + "/", StringComparison.Ordinal))
            .OrderByDescending(n => n.Length)
            .FirstOrDefault();
        if (match is not null) return (match, text.Length > match.Length ? text[(match.Length + 1)..] : "");
        var slash = text.IndexOf('/');
        return slash < 0 ? (text, "") : (text[..slash], text[(slash + 1)..]);
    }

    /// <summary>The commit for a branch name, tag or commit id.</summary>
    public async Task<string> ResolveAsync(string reference, CancellationToken ct = default)
    {
        if (Branches.FirstOrDefault(b => b.Name == reference) is { } branch) return branch.Sha;
        if (reference.Length == 40 && reference.All(Uri.IsHexDigit)) return reference.ToLowerInvariant();
        return await Client.ResolveCommitAsync(Repo.Owner, Repo.Name, reference, ct);
    }

    /// <summary>
    /// The commit to compare <paramref name="headSha"/> with when the user picks <paramref name="baseRef"/>: where the
    /// head branched off the base, as on GitHub, so changes made on the base since then are not shown as undone.
    /// Falls back to the tip of the base when the head is not ahead of it, or when GitHub cannot tell.
    /// </summary>
    public async Task<(string Sha, bool IsForkPoint)> CompareBaseAsync(string baseRef, string headSha, CancellationToken ct = default)
    {
        var baseSha = await ResolveAsync(baseRef, ct);
        if (baseSha == headSha) return (baseSha, false);
        try
        {
            var mergeBase = await Client.GetMergeBaseAsync(Repo.Owner, Repo.Name, baseSha, headSha, ct);
            return mergeBase == baseSha || mergeBase == headSha ? (baseSha, false) : (mergeBase, true);
        }
        catch (GitHubException)
        {
            return (baseSha, false);
        }
    }

    public async Task<GitHubTree> GetTreeAsync(string commitSha, CancellationToken ct = default)
    {
        if (_trees.TryGetValue(commitSha, out var tree)) return tree;
        tree = await Client.GetTreeAsync(Repo.Owner, Repo.Name, commitSha, ct);
        _trees[commitSha] = tree;
        return tree;
    }

    /// <summary>
    /// Factory folders matching <paramref name="path"/>: the folder itself, the factory it is inside, or the factories
    /// below it. With no path, every factory in the repository.
    /// </summary>
    public static IReadOnlyList<string> RootsFor(GitHubTree tree, string? path)
    {
        var roots = tree.FactoryRoots;
        path = (path ?? "").Trim('/');
        if (path.Length == 0) return roots;
        if (roots.Contains(path)) return [path];
        var inside = roots.Where(r => r.Length == 0 || path.StartsWith(r + "/", StringComparison.Ordinal)).OrderByDescending(r => r.Length).FirstOrDefault();
        if (inside is not null) return [inside];
        return roots.Where(r => r.StartsWith(path + "/", StringComparison.Ordinal)).ToList();
    }

    /// <summary>The factory folders whose files differ between two commits (any file added, removed or changed).</summary>
    public static IReadOnlyList<string> ChangedRoots(GitHubTree head, GitHubTree @base, IReadOnlyList<string> roots)
    {
        var before = @base.Files.ToDictionary(f => f.Path, f => f.Sha, StringComparer.Ordinal);
        var after = head.Files.ToDictionary(f => f.Path, f => f.Sha, StringComparer.Ordinal);
        var changed = before.Keys.Union(after.Keys)
            .Where(p => !before.TryGetValue(p, out var a) || !after.TryGetValue(p, out var b) || a != b)
            .ToList();
        return roots.Where(r => changed.Any(p => r.Length == 0 || p.StartsWith(r + "/", StringComparison.Ordinal))).ToList();
    }

    public Task<FactoryWorkspace> LoadAsync(GitHubTree tree, string root, IProgress<(int Done, int Total)>? progress = null, CancellationToken ct = default)
    {
        var name = root.Length == 0 ? Repo.Name : root[(root.LastIndexOf('/') + 1)..];
        return Client.LoadFactoryAsync(Repo.Owner, Repo.Name, tree, root, name, progress, ct);
    }

    /// <summary>Link to a folder of a branch or commit on github.com.</summary>
    public string WebUrl(string reference, string root) =>
        $"https://github.com/{Repo.Owner}/{Repo.Name}/tree/{reference}{(root.Length == 0 ? "" : "/" + root)}";
}
