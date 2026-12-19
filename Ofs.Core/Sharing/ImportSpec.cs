using System.Text.RegularExpressions;
using Ofs.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace Ofs.Core.Sharing;

/// <summary>The include and exclude lists of one per-kind selector in an import file.</summary>
public sealed record ImportSelector(IReadOnlyList<string> Include, IReadOnlyList<string> Exclude);

/// <summary>
/// What an <c>imports/&lt;alias&gt;.yaml</c> file asks for (SPEC §4.1): the shared-source repository, the ref and folder
/// to read, and the bundles and per-kind selectors that pick components from it.
/// </summary>
public sealed partial class ImportSpec
{
    /// <summary>The component kinds a bundle or selector can name, in the spec's order.</summary>
    public static readonly IReadOnlyList<string> Kinds = ["blueprints", "workers", "settings", "runners", "automations", "scorers", "routers", "skills"];

    private ImportSpec(string alias, string? host, string owner, string repo, string? reference, string? path,
        IReadOnlyList<string> bundles, IReadOnlyDictionary<string, ImportSelector> selectors)
    {
        Alias = alias;
        Host = host;
        Owner = owner;
        Repo = repo;
        Ref = reference;
        Path = path;
        Bundles = bundles;
        Selectors = selectors;
    }

    public string Alias { get; }

    /// <summary>The code forge from <c>codeForge</c> or a <c>host:</c> prefix, lower-cased; null for the factory's default.</summary>
    public string? Host { get; }

    public string Owner { get; }

    public string Repo { get; }

    /// <summary>The pinned commit, tag or branch; null tracks the default branch.</summary>
    public string? Ref { get; }

    /// <summary>The shared-source directory inside the repository, without slashes at either end; null for the root.</summary>
    public string? Path { get; }

    public IReadOnlyList<string> Bundles { get; }

    /// <summary>Per-kind selectors, keyed by kind (<c>workers</c>, <c>runners</c>…).</summary>
    public IReadOnlyDictionary<string, ImportSelector> Selectors { get; }

    public string Slug => $"{Owner}/{Repo}";

    /// <summary>"matttanguayuno/factory-components", with "@v1" and "/folder" when the import names them.</summary>
    public string SourceLabel => Slug + (Path is null ? "" : $"/{Path}") + (Ref is null ? "" : $"@{Ref}");

    /// <summary>True when the source is on GitHub, the only code forge OFS Studio can read.</summary>
    public bool IsGitHub => Host is null or "github" or "github.com" or "www.github.com";

    /// <summary>True when <see cref="Ref"/> is a full commit id, so the files can never change.</summary>
    public bool IsPinnedToCommit => Ref is not null && CommitId().IsMatch(Ref);

    /// <summary>Identifies what is read, so two imports of the same source share one download.</summary>
    public string CacheKey => $"{Host}|{Owner}/{Repo}@{Ref}:{Path}";

    /// <summary>
    /// Reads an import file. Returns null, with <paramref name="problem"/> saying why, when there is no usable
    /// <c>source</c>; the schema reports the details.
    /// </summary>
    public static ImportSpec? Parse(string alias, YamlNode? root, out string? problem)
    {
        problem = null;
        string? host = null, owner = null, repo = null, reference = null;
        switch (root.Get("source"))
        {
            case YamlScalarNode s when s.AsString() is { } text:
                (host, owner, repo, reference) = ParseShorthand(text.Trim());
                break;
            case YamlMappingNode m:
                host = m.Str("codeForge");
                owner = m.Str("owner");
                repo = m.Str("repo");
                reference = m.Str("ref");
                break;
        }

        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(repo))
        {
            problem = "It does not say which repository to borrow from (source: owner/repository).";
            return null;
        }

        var path = root.Str("path")?.Trim().Trim('/');
        if (string.IsNullOrEmpty(path)) path = null;
        else if (path.Split('/').Any(p => p is ".." or ".") || path.Contains('\\') || path.Contains(':'))
        {
            problem = $"path '{path}' must be a folder inside the repository.";
            return null;
        }

        var selectors = new Dictionary<string, ImportSelector>(StringComparer.Ordinal);
        foreach (var kind in Kinds)
        {
            if (root.Get(kind) is YamlMappingNode sel)
                selectors[kind] = new ImportSelector(sel.StrList("include"), sel.StrList("exclude"));
        }

        return new ImportSpec(alias, host?.Trim().ToLowerInvariant(), owner.Trim(), repo.Trim(), string.IsNullOrWhiteSpace(reference) ? null : reference.Trim(),
            path, root.StrList("bundles"), selectors);
    }

    /// <summary><c>[&lt;host&gt;:]&lt;owner&gt;/&lt;repo&gt;[@&lt;ref&gt;]</c>: the ref follows the last @, and owner and repo split at the last /.</summary>
    private static (string? Host, string? Owner, string? Repo, string? Ref) ParseShorthand(string text)
    {
        string? host = null, reference = null;
        var at = text.LastIndexOf('@');
        if (at >= 0)
        {
            reference = text[(at + 1)..];
            text = text[..at];
        }

        var colon = text.IndexOf(':');
        var slash = text.IndexOf('/');
        if (colon >= 0 && (slash < 0 || colon < slash))
        {
            host = text[..colon];
            text = text[(colon + 1)..];
        }

        var last = text.LastIndexOf('/');
        return last <= 0 || last == text.Length - 1 ? (host, null, null, reference) : (host, text[..last], text[(last + 1)..], reference);
    }

    [GeneratedRegex("^[0-9a-f]{40}$")]
    private static partial Regex CommitId();
}
