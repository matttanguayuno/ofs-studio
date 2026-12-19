using System.Text.RegularExpressions;

namespace Ofs.Core.GitHub;

/// <summary>
/// What the user typed to open a factory on GitHub: <c>owner/repo</c>, a repository link, a link to a folder or file
/// (<c>/tree/branch/path</c>, <c>/blob/branch/path/factory.yaml</c>) or a pull request link.
/// </summary>
public sealed partial record GitHubLink(string Owner, string Repo, string? RefAndPath = null, int? PullNumber = null)
{
    public string Slug => $"{Owner}/{Repo}";

    /// <summary>
    /// Branch and folder as one string (<c>factory/fix-x/examples/linear</c>): branch names can contain slashes, so
    /// they are told apart later, against the repository's branches.
    /// </summary>
    public bool HasRefAndPath => !string.IsNullOrEmpty(RefAndPath);

    public static bool TryParse(string? input, out GitHubLink link, out string error)
    {
        link = new GitHubLink("", "");
        error = "";
        var text = (input ?? "").Trim();
        if (text.Length == 0)
        {
            error = "Type a repository, like owner/repo, or paste a GitHub link.";
            return false;
        }

        // Drop the scheme, "www." and a query or fragment.
        text = SchemeRegex().Replace(text, "");
        var cut = text.IndexOfAny(['?', '#']);
        if (cut >= 0) text = text[..cut];
        if (text.StartsWith("github.com/", StringComparison.OrdinalIgnoreCase)) text = text["github.com/".Length..];
        else if (text.Contains('.') && text.IndexOf('/') > text.IndexOf('.') && !text.StartsWith('.'))
        {
            var host = text[..text.IndexOf('/')];
            if (host.Contains('.'))
            {
                error = $"Only github.com links can be opened, not {host}.";
                return false;
            }
        }

        var parts = text.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || !NameRegex().IsMatch(parts[0]) || !NameRegex().IsMatch(parts[1].Replace(".git", "")))
        {
            error = "That doesn't look like a GitHub repository. Use owner/repo, for example warpdotdev/warp-factory-examples.";
            return false;
        }

        var owner = parts[0];
        var repo = parts[1].EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? parts[1][..^4] : parts[1];
        if (parts.Length == 2)
        {
            link = new GitHubLink(owner, repo);
            return true;
        }

        switch (parts[2])
        {
            case "pull" or "pulls" when parts.Length >= 4 && int.TryParse(parts[3], out var number) && number > 0:
                link = new GitHubLink(owner, repo, PullNumber: number);
                return true;
            case "tree" or "blob" when parts.Length >= 4:
            {
                var rest = string.Join('/', parts[3..]);
                // A link to factory.yaml (or any file) opens the folder it is in.
                if (parts[2] == "blob" && rest.Contains('/')) rest = rest[..rest.LastIndexOf('/')];
                link = new GitHubLink(owner, repo, Uri.UnescapeDataString(rest));
                return true;
            }
            default:
                link = new GitHubLink(owner, repo);
                return true;
        }
    }

    [GeneratedRegex(@"^(https?://)?(www\.)?", RegexOptions.IgnoreCase)]
    private static partial Regex SchemeRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_.-]+$")]
    private static partial Regex NameRegex();
}
