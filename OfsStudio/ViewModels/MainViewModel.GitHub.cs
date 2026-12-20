using System.Runtime.CompilerServices;
using Ofs.Core;
using Ofs.Core.GitHub;
using Ofs.Core.Workspace;

namespace OfsStudio.ViewModels;

/// <summary>Opening a factory from GitHub, switching branches, and comparing with another branch.</summary>
public sealed partial class MainViewModel
{
    private static readonly HttpClient s_http = new() { Timeout = TimeSpan.FromSeconds(60) };

    /// <summary>Which GitHub branch and folder each open factory came from (Back can return to an earlier one).</summary>
    private readonly ConditionalWeakTable<FactoryWorkspace, GitHubOrigin> _origins = new();

    // What was typed last time, so opening another factory does not mean typing them again. The token stays in
    // memory only, and goes only to GitHub.
    private string _lastLink = "";
    private string _lastToken = "";

    /// <summary>Shows the "Open from GitHub" dialog. Set by the page.</summary>
    public Func<GitHubOpenViewModel, Func<GitHubOpenViewModel, Task<bool>>, Task>? ShowGitHubDialogAsync { get; set; }

    public BranchPicker SwitchBranchPicker => _switchPicker ??= new BranchPicker(
        "Switch branch", "Opens the same factory folder on another branch.", SwitchBranchAsync);

    public BranchPicker ComparePicker => _comparePicker ??= new BranchPicker(
        "Compare with", "Shows what this version changes compared with the branch you pick.", CompareWithAsync);

    private BranchPicker? _switchPicker;
    private BranchPicker? _comparePicker;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGitHub), nameof(GitHubRefLabel), nameof(GitHubUrl))]
    private GitHubOrigin? _gitHub;

    public bool IsGitHub => GitHub is not null;

    public string GitHubRefLabel => GitHub?.RefLabel ?? "";

    public string GitHubUrl => GitHub?.WebUrl ?? "https://github.com";

    partial void OnGitHubChanged(GitHubOrigin? value)
    {
        if (value is null) return;
        var source = value.Source;
        SwitchBranchPicker.SetBranches(source.Branches, value.Pull is null ? value.Ref : null, source.Repo.DefaultBranch, "open");
        ComparePicker.SetBranches(source.Branches, value.Pull is null ? value.Ref : null, source.Repo.DefaultBranch, "your edits only");
    }

    [RelayCommand]
    private async Task OpenGitHub()
    {
        if (ShowGitHubDialogAsync is null || !await ConfirmLeaveAsync()) return;
        var dialog = new GitHubOpenViewModel { Link = _lastLink, Token = _lastToken };
        await ShowGitHubDialogAsync(dialog, NextGitHubStepAsync);
    }

    /// <summary>
    /// Opens a GitHub link given in the web address (?open=…, with &amp;factory=… naming one factory of several): the
    /// "See it in OFS Studio" links of the factory check on pull requests come here. A pull request opens on its
    /// changes. The dialog shows the progress, and stays up with the error if GitHub refuses.
    /// </summary>
    public async Task OpenLinkAsync(string link, string? factory)
    {
        if (ShowGitHubDialogAsync is null) return;
        var dialog = new GitHubOpenViewModel { Link = link, Token = _lastToken, OpenAtOnce = true, WantedFactory = factory };
        await ShowGitHubDialogAsync(dialog, NextGitHubStepAsync);
    }

    /// <summary>The dialog's Open button. Returns true when a factory was opened (the dialog then closes).</summary>
    private async Task<bool> NextGitHubStepAsync(GitHubOpenViewModel d)
    {
        d.Error = null;
        d.IsBusy = true;
        try
        {
            if (d.IsPickingFactory)
            {
                if (d.SelectedFactory is not { } choice)
                {
                    d.Error = "Pick a factory first.";
                    return false;
                }

                return await OpenGitHubFactoryAsync(d, choice.Root);
            }

            if (!GitHubLink.TryParse(d.Link, out var link, out var error))
            {
                d.Error = error;
                return false;
            }

            _lastLink = d.Link.Trim();
            _lastToken = d.Token.Trim();
            d.Progress = $"Looking up {link.Slug}…";
            var client = new GitHubClient(s_http, d.Token);
            var source = await GitHubSource.OpenAsync(client, link.Owner, link.Repo);
            string reference, commit, path = "";
            if (link.PullNumber is { } number)
            {
                var pull = await client.GetPullAsync(source.Repo.Owner, source.Repo.Name, number);
                d.Pull = pull;
                reference = pull.HeadRef;
                commit = pull.HeadSha;
            }
            else
            {
                (reference, path) = link.HasRefAndPath ? source.SplitRefAndPath(link.RefAndPath!) : (source.Repo.DefaultBranch, "");
                d.Progress = $"Reading the file list of {reference}…";
                commit = await source.ResolveAsync(reference);
            }

            d.Progress = $"Reading the file list of {(d.Pull is { } p ? $"pull request #{p.Number}" : reference)}…";
            var tree = await source.GetTreeAsync(commit);
            d.Source = source;
            d.Tree = tree;
            d.Ref = reference;
            var roots = GitHubSource.RootsFor(tree, path);
            if (roots.Count == 0)
            {
                d.Error = tree.FactoryRoots.Count == 0
                    ? $"{source.Slug} has no factory.yaml on {DescribeRef(d)}."
                    : $"There is no factory.yaml in '{path}' on {DescribeRef(d)}.";
                if (tree.Truncated) d.Error += " The repository is too large for GitHub to list every file at once.";
                return false;
            }

            if (roots.Count == 1) return await OpenGitHubFactoryAsync(d, roots[0]);
            if (d.WantedFactory is { } wanted && roots.Contains(wanted)) return await OpenGitHubFactoryAsync(d, wanted);

            // In a repository of many factories, a pull request or a branch usually changes one: put those first.
            IReadOnlyList<string> changed = [];
            var compareWith = d.Pull?.BaseRef ?? (reference != source.Repo.DefaultBranch ? source.Repo.DefaultBranch : null);
            if (compareWith is not null)
            {
                try
                {
                    d.Progress = "Finding the factories it changes…";
                    var (baseSha, _) = await source.CompareBaseAsync(compareWith, commit);
                    if (baseSha != commit) changed = GitHubSource.ChangedRoots(tree, await source.GetTreeAsync(baseSha), roots);
                }
                catch (GitHubException)
                {
                    // Only an ordering hint.
                }
            }

            if (d.Pull is not null && changed.Count == 1) return await OpenGitHubFactoryAsync(d, changed[0]);

            d.Factories.Clear();
            var note = d.Pull is not null ? "changed in this pull request" : $"changed on {reference}";
            foreach (var r in changed) d.Factories.Add(new FactoryChoice(r, source.Repo.Name, note));
            foreach (var r in roots.Except(changed)) d.Factories.Add(new FactoryChoice(r, source.Repo.Name));
            d.SelectedFactory = d.Factories[0];
            d.PickTitle = changed.Count > 0
                ? $"{source.Slug} has {roots.Count} factories; {DescribeRef(d)} changes {(changed.Count == 1 ? "one" : changed.Count.ToString())} of them. Which one?"
                : $"{source.Slug} has {roots.Count} factories on {DescribeRef(d)}. Which one?";
            d.IsPickingFactory = true;
            return false;
        }
        catch (GitHubException ex)
        {
            d.Error = ex.Message;
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException)
        {
            d.Error = $"Could not read from GitHub: {ex.Message}";
            return false;
        }
        finally
        {
            d.IsBusy = false;
            d.Progress = null;
        }
    }

    private static string DescribeRef(GitHubOpenViewModel d) => d.Pull is { } p ? $"pull request #{p.Number}" : $"'{d.Ref}'";

    private async Task<bool> OpenGitHubFactoryAsync(GitHubOpenViewModel d, string root)
    {
        var source = d.Source!;
        var tree = d.Tree!;
        var progress = new Progress<(int Done, int Total)>(p => d.Progress = $"Reading files… {p.Done} of {p.Total}");
        d.Progress = "Reading files…";
        var ws = await source.LoadAsync(tree, root, progress);
        var origin = new GitHubOrigin(source, d.Ref, tree.CommitSha, root, d.Pull);
        _origins.AddOrUpdate(ws, origin);
        Navigate(() => Load(ws, SourceFor(origin)));
        ShowMessage(origin.Pull is { } pull
            ? $"Opened pull request #{pull.Number}: {pull.Title}"
            : $"Opened {ws.Files.Count} files from {origin.Location} on {origin.RefLabel}. Edits stay here until you save a copy to a folder.");

        // A pull request opens on its changes.
        if (origin.Pull is { } pr) _ = DispatcherQueueCompare(pr.BaseRef);
        return true;
    }

    private async Task DispatcherQueueCompare(string baseRef)
    {
        // Let the dialog close first.
        await Task.Yield();
        await CompareWithAsync(baseRef);
    }

    // The branch has its own button next to this.
    private static string SourceFor(GitHubOrigin origin) => $"GitHub · {origin.Location}";

    private async Task SwitchBranchAsync(string branch)
    {
        if (GitHub is not { } origin || (branch == origin.Ref && origin.Pull is null)) return;
        if (!await ConfirmLeaveAsync()) return;
        var comparingWith = Changes.IsActive ? Changes.BaseRef : null;
        IsBusy = true;
        try
        {
            var commit = await origin.Source.ResolveAsync(branch);
            var tree = await origin.Source.GetTreeAsync(commit);
            if (!tree.FactoryRoots.Contains(origin.Root))
            {
                ShowMessage($"'{branch}' has no factory in {(origin.Root.Length == 0 ? "the top folder" : origin.Root)}.", true);
                return;
            }

            var ws = await origin.Source.LoadAsync(tree, origin.Root);
            var next = new GitHubOrigin(origin.Source, branch, commit, origin.Root);
            _origins.AddOrUpdate(ws, next);
            var view = View == StudioView.Changes ? StudioView.Overview : View;
            var scope = Blueprint.ScopePath;
            var file = Document.File?.Path;
            Navigate(() =>
            {
                Load(ws, SourceFor(next));
                if (view == StudioView.Blueprint)
                {
                    Blueprint.ShowScope(scope);
                    ShowBlueprint();
                }
                else if (view == StudioView.Document && file is not null && ws.Get(file) is not null)
                {
                    OpenFile(file);
                }
            });
            ShowMessage($"Switched to {branch}.");
        }
        catch (GitHubException ex)
        {
            ShowMessage(ex.Message, true);
            return;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ShowMessage($"Could not read from GitHub: {ex.Message}", true);
            return;
        }
        finally
        {
            IsBusy = false;
        }

        if (comparingWith is not null && comparingWith != branch) await CompareWithAsync(comparingWith);
    }

    /// <summary>Compares the factory as it is now (unsaved edits included) with the same folder on another branch.</summary>
    private async Task CompareWithAsync(string baseRef)
    {
        if (GitHub is not { } origin || Workspace is not { } ws || Analysis is null) return;
        IsBusy = true;
        try
        {
            var (sha, isForkPoint) = await origin.Source.CompareBaseAsync(baseRef, origin.Commit);
            var tree = await origin.Source.GetTreeAsync(sha);
            var exists = tree.FactoryRoots.Contains(origin.Root);
            var baseWs = exists ? await origin.Source.LoadAsync(tree, origin.Root) : new FactoryWorkspace(baseRef);

            // Both sides need their borrowed parts, or every borrowed stage would look new.
            if (Ofs.Core.Sharing.SharedParts.HasImports(baseWs))
            {
                baseWs.Shared = ws.Shared is { } current && current.Signature == Ofs.Core.Sharing.SharedParts.SignatureOf(baseWs)
                    ? current
                    : await LoadSharedFor(baseWs);
            }

            if (Workspace != ws || Analysis is null) return;

            var head = origin.RefLabel;
            var title = sha == origin.Commit
                ? $"Your edits to {head}"
                : isForkPoint
                    ? $"Changes on {head} since it branched from {baseRef}"
                    : $"Changes on {head} compared with {baseRef}";
            var note = !exists
                ? $"{baseRef} has no factory in this folder, so everything is new."
                : isForkPoint ? $"Compared with {baseRef} as it was at {sha[..7]}, where this branch started, as GitHub does." : null;
            Changes.Start(FactoryAnalyzer.Analyze(baseWs).Model, Analysis.Model, baseRef, title, note, ws);
            RebuildExplorer();
            ShowChanges();
        }
        catch (GitHubException ex)
        {
            ShowMessage(ex.Message, true);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ShowMessage($"Could not read from GitHub: {ex.Message}", true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private GitHubOrigin? Origin(FactoryWorkspace ws) => _origins.TryGetValue(ws, out var o) ? o : null;

    [RelayCommand]
    private void StopComparing()
    {
        if (!Changes.IsActive) return;
        var wasShowing = View == StudioView.Changes;
        Changes.Stop();
        RebuildExplorer();
        if (wasShowing) ShowOverview();
    }

    [RelayCommand]
    public void ShowChanges()
    {
        if (!Changes.IsActive) return;
        Navigate(() =>
        {
            View = StudioView.Changes;
            SelectExplorer(ChangesId);
        });
    }
}
