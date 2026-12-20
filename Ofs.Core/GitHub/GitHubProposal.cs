using System.Net;
using System.Text;
using Ofs.Core.Compare;
using Ofs.Core.Workspace;

namespace Ofs.Core.GitHub;

/// <summary>Where proposed edits go, worked out with the token before anything is written.</summary>
/// <param name="Repo">The repository the pull request is opened in, as the token sees it.</param>
/// <param name="BaseBranch">The branch a new pull request goes into.</param>
/// <param name="AddTo">The pull request the edits can be added to instead (the token may push to its branch), if any.</param>
/// <param name="NeedsFork">The token can't push to <paramref name="Repo"/>: a new pull request comes from the token's own copy of it.</param>
public sealed record ProposalPlan(GitHubRepoInfo Repo, string BaseBranch, GitHubPull? AddTo, bool NeedsFork);

/// <param name="HeadRepo">Where the branch is (<c>owner/name</c>): the repository itself, or a fork of it.</param>
public sealed record ProposalResult(GitHubPull Pull, string Branch, string HeadRepo, string CommitSha, bool AddedToExisting);

/// <summary>
/// Sends edits made in OFS Studio back to GitHub as a pull request: a commit of the changed files on top of the
/// commit they were read from, on a new branch (or on the branch of the pull request they came from).
/// </summary>
public static class GitHubProposal
{
    public const string StudioUrl = "https://matttanguayuno.github.io/ofs-studio/";

    /// <summary>Works out where the edits can go. Reads only.</summary>
    /// <param name="reference">The branch (or commit) the factory was read from.</param>
    /// <param name="pull">The pull request it was read from, if any.</param>
    public static async Task<ProposalPlan> PlanAsync(GitHubClient client, string owner, string repo, string reference, IReadOnlyCollection<string> branches,
        GitHubPull? pull, CancellationToken ct = default)
    {
        var info = await client.GetRepositoryAsync(owner, repo, ct);
        GitHubPull? addTo = null;
        var headInRepo = pull is not null && (pull.HeadRepo is null || string.Equals(pull.HeadRepo, info.Slug, StringComparison.OrdinalIgnoreCase));
        if (pull is not null)
        {
            if (headInRepo)
            {
                if (info.CanPush) addTo = pull;
            }
            else if (Split(pull.HeadRepo!) is var (headOwner, headName))
            {
                try
                {
                    if ((await client.GetRepositoryAsync(headOwner, headName, ct)).CanPush) addTo = pull;
                }
                catch (GitHubException)
                {
                    // Someone else's fork: a new pull request instead.
                }
            }
        }

        // Edits to a pull request go into its branch when that is in this repository, so the new pull request holds
        // only the edits; otherwise into the branch it was going into.
        var baseBranch = pull is not null
            ? headInRepo ? pull.HeadRef : pull.BaseRef
            : branches.Contains(reference) ? reference : info.DefaultBranch;
        return new ProposalPlan(info, baseBranch, addTo, !info.CanPush);
    }

    /// <summary>
    /// Commits <paramref name="files"/> on top of <paramref name="baseCommit"/> and opens a pull request (or, with
    /// <paramref name="addToExisting"/>, adds the commit to <see cref="ProposalPlan.AddTo"/>).
    /// </summary>
    public static async Task<ProposalResult> SubmitAsync(GitHubClient client, ProposalPlan plan, string baseCommit, IReadOnlyList<GitHubFileChange> files,
        string title, string body, bool addToExisting, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (files.Count == 0) throw new GitHubException("There are no edits to propose.");
        var message = $"{title}\n\nProposed with OFS Studio ({StudioUrl}).";

        if (addToExisting)
        {
            var pull = plan.AddTo ?? throw new GitHubException("This token can't add commits to that pull request's branch. Propose your edits as a new pull request instead.");
            var (o, n) = Split(pull.HeadRepo ?? plan.Repo.Slug) ?? (plan.Repo.Owner, plan.Repo.Name);
            progress?.Report("Saving your edits…");
            var sha = await client.CreateCommitAsync(o, n, baseCommit, files, message, ct);
            progress?.Report($"Adding them to pull request #{pull.Number}…");
            await client.MoveBranchAsync(o, n, pull.HeadRef, sha, ct);
            return new ProposalResult(pull with { HeadSha = sha }, pull.HeadRef, $"{o}/{n}", sha, true);
        }

        var (owner, name) = (plan.Repo.Owner, plan.Repo.Name);
        if (plan.NeedsFork)
        {
            progress?.Report($"You can't write to {plan.Repo.Slug}, so making your own copy of it…");
            var fork = await client.ForkAsync(plan.Repo.Owner, plan.Repo.Name, ct);
            (owner, name) = (fork.Owner, fork.Name);
        }

        progress?.Report("Saving your edits…");
        var commit = await CommitAsync(client, owner, name, baseCommit, files, message, plan.NeedsFork, ct);

        var branch = BranchNameFor(title);
        for (var i = 2; !await client.TryCreateBranchAsync(owner, name, branch, commit, ct); i++)
        {
            if (i > 30) throw new GitHubException($"Couldn't find a free branch name for the pull request in {owner}/{name}.");
            branch = $"{BranchNameFor(title)}-{i}";
        }

        progress?.Report("Opening the pull request…");
        var head = plan.NeedsFork ? $"{owner}:{branch}" : branch;
        var created = await client.CreatePullAsync(plan.Repo.Owner, plan.Repo.Name, title, body, head, plan.BaseBranch, ct);
        return new ProposalResult(created, branch, $"{owner}/{name}", commit, false);
    }

    // A fork is made in the background: its files can take a few seconds to show.
    private static async Task<string> CommitAsync(GitHubClient client, string owner, string name, string baseCommit, IReadOnlyList<GitHubFileChange> files,
        string message, bool freshFork, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await client.CreateCommitAsync(owner, name, baseCommit, files, message, ct);
            }
            catch (GitHubException ex) when (freshFork && attempt < 8 && ex.Status is HttpStatusCode.NotFound or HttpStatusCode.Conflict or HttpStatusCode.UnprocessableEntity)
            {
                await Task.Delay(TimeSpan.FromSeconds(1.5 * attempt), ct);
            }
        }
    }

    /// <summary>The changed files of a factory read from folder <paramref name="root"/>, as repository paths, keeping each file's mode.</summary>
    public static IReadOnlyList<GitHubFileChange> ChangesOf(FactoryWorkspace ws, string root, GitHubTree? tree = null)
    {
        var prefix = root.Length == 0 ? "" : root.TrimEnd('/') + "/";
        var modes = tree?.Files.ToDictionary(f => f.Path, f => f.Mode, StringComparer.Ordinal) ?? [];
        return ws.Files
            .Where(f => f.IsDirty && !f.IsBorrowed)
            .Select(f => new GitHubFileChange(prefix + f.Path, f.Text, modes.TryGetValue(prefix + f.Path, out var mode) ? mode : "100644"))
            .ToList();
    }

    /// <summary>A pull request title for the changes: the change itself when there is one, else a count.</summary>
    public static string SuggestTitle(FactoryComparison? comparison, string factoryName)
    {
        // Paths (arrows between stages) mostly follow from a stage added or removed: name the stages first.
        var all = comparison?.Items ?? [];
        var main = all.Where(i => !i.Title.Contains(" → ", StringComparison.Ordinal)).ToList();
        var items = main.Count > 0 ? main : all;
        var title = items.Count switch
        {
            0 => $"Update the {factoryName} factory",
            1 => items[0].Title,
            2 => $"{items[0].Title}, and one more change",
            _ => $"{items[0].Title}, and {items.Count - 1} more changes",
        };
        return title.Length <= 80 ? title : title[..79].TrimEnd() + "…";
    }

    /// <summary>The pull request's description: what the person wrote, then the list of changes and files.</summary>
    public static string Body(string? description, FactoryComparison? comparison, IReadOnlyList<GitHubFileChange> files)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(description)) sb.AppendLine(description.Trim()).AppendLine();
        var items = comparison?.Items ?? [];
        if (items.Count > 0)
        {
            sb.AppendLine($"Changes made in [OFS Studio]({StudioUrl}):").AppendLine();
            foreach (var item in items.Take(30))
            {
                var mark = item.Kind switch { ChangeKind.Added => "🟩", ChangeKind.Removed => "🟥", _ => "🟨" };
                sb.AppendLine($"- {mark} {item.Title}{(string.IsNullOrEmpty(item.Detail) ? "" : $": {item.Detail}")}");
            }

            if (items.Count > 30) sb.AppendLine($"- …and {items.Count - 30} more");
            sb.AppendLine();
        }
        else
        {
            sb.AppendLine($"Edited in [OFS Studio]({StudioUrl}).").AppendLine();
        }

        sb.AppendLine(files.Count == 1 ? $"File: `{files[0].Path}`" : $"Files: {string.Join(", ", files.Select(f => $"`{f.Path}`"))}");
        return sb.ToString().TrimEnd() + "\n";
    }

    /// <summary>A branch name from a title, such as <c>ofs-studio/added-stage-accessibility-check</c>.</summary>
    public static string BranchNameFor(string title)
    {
        var sb = new StringBuilder();
        foreach (var c in title.ToLowerInvariant())
        {
            if (c is >= 'a' and <= 'z' or >= '0' and <= '9') sb.Append(c);
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
            if (sb.Length >= 40) break;
        }

        var slug = sb.ToString().Trim('-');
        return "ofs-studio/" + (slug.Length == 0 ? "edits" : slug);
    }

    private static (string Owner, string Name)? Split(string slug) =>
        slug.IndexOf('/') is var i and > 0 ? (slug[..i], slug[(i + 1)..]) : null;
}
