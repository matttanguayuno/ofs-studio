using Ofs.Core;
using Ofs.Core.Compare;
using Ofs.Core.GitHub;

namespace OfsStudio.ViewModels;

/// <summary>Proposing the edits made to a factory opened from GitHub, as a pull request.</summary>
public sealed partial class MainViewModel
{
    /// <summary>Shows the "Propose change" dialog. Set by the page.</summary>
    public Func<ProposeChangeViewModel, Func<ProposeChangeViewModel, Task<bool>>, Task>? ShowProposeDialogAsync { get; set; }

    [RelayCommand]
    private async Task ProposeChange()
    {
        if (GitHub is not { } origin || Workspace is not { } ws || Analysis is null || ShowProposeDialogAsync is null) return;
        var files = GitHubProposal.ChangesOf(ws, origin.Root);
        if (files.Count == 0)
        {
            ShowMessage("Nothing to propose yet: change the factory first, then press Propose change.");
            return;
        }

        var comparison = FactoryComparison.Compare(FactoryAnalyzer.Analyze(ws.SavedCopy()).Model, Analysis.Model);
        var dialog = new ProposeChangeViewModel
        {
            Where = origin.Pull is { } p ? $"{origin.Source.Slug} (pull request #{p.Number})" : $"{origin.Source.Slug}, into {origin.RefLabel}",
            FromPull = origin.Pull?.Number,
            AddToPull = origin.Pull is not null,
            Title = GitHubProposal.SuggestTitle(comparison, FactoryName),
            Token = _lastToken,
        };
        dialog.SetChanges(comparison.Items, files.Select(f => f.Path).ToList());
        await ShowProposeDialogAsync(dialog, d => SubmitProposalAsync(d, origin, ws, comparison));
    }

    /// <summary>The dialog's button. Returns true once the pull request is open.</summary>
    private async Task<bool> SubmitProposalAsync(ProposeChangeViewModel d, GitHubOrigin origin, Ofs.Core.Workspace.FactoryWorkspace ws, FactoryComparison comparison)
    {
        d.Error = null;
        if (string.IsNullOrWhiteSpace(d.Title))
        {
            d.Error = "Give the pull request a title.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(d.Token))
        {
            d.Error = "Paste a GitHub token that can write to the repository (\"Make a token\" shows how).";
            return false;
        }

        _lastToken = d.Token.Trim();
        d.IsBusy = true;
        try
        {
            var client = new GitHubClient(s_http, d.Token);
            d.Progress = "Checking what the token can do…";
            var source = origin.Source;
            var plan = await GitHubProposal.PlanAsync(client, source.Repo.Owner, source.Repo.Name, origin.Ref,
                source.Branches.Select(b => b.Name).ToList(), origin.Pull);
            if (d.AddToPull && plan.AddTo is null)
            {
                d.Error = $"This token can't add commits to pull request #{origin.Pull?.Number}'s branch. Choose to open a new pull request instead.";
                return false;
            }

            var files = GitHubProposal.ChangesOf(ws, origin.Root, await source.GetTreeAsync(origin.Commit));
            var body = GitHubProposal.Body(d.Description, comparison, files);
            var result = await GitHubProposal.SubmitAsync(client, plan, origin.Commit, files, d.Title.Trim(), body, d.AddToPull,
                new Progress<string>(p => d.Progress = p));

            // The edits are on GitHub now: the factory continues from there, as the pull request.
            foreach (var f in ws.Files)
            {
                if (f.IsDirty) f.MarkSaved();
            }

            var next = new GitHubOrigin(source, result.Pull.HeadRef, result.CommitSha, origin.Root, result.Pull);
            _origins.AddOrUpdate(ws, next);
            if (Workspace == ws)
            {
                GitHub = next;
                SourceText = SourceFor(next);
                UpdateDirty();
                RebuildExplorer();
            }

            d.DoneText = result.AddedToExisting ? $"Added to pull request #{result.Pull.Number}" : $"Pull request #{result.Pull.Number} is open";
            d.DoneDetail = (plan.NeedsFork && !result.AddedToExisting
                    ? $"Your edits are on a copy of the repository in your account ({result.HeadRepo}), proposed to {source.Slug}. "
                    : "")
                + "Someone with access reviews it and merges it. If the repository checks factories, a comment shows what changed. Further edits here can be added to it.";
            d.PullUrl = Uri.TryCreate(result.Pull.HtmlUrl, UriKind.Absolute, out var url) ? url : null;
            d.PullLinkText = $"See pull request #{result.Pull.Number} on GitHub";
            d.IsDone = true;
            ShowMessage(result.AddedToExisting ? $"Added your edits to pull request #{result.Pull.Number}." : $"Opened pull request #{result.Pull.Number}: {result.Pull.Title}");
            return true;
        }
        catch (GitHubException ex)
        {
            d.Error = ex.Message;
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException)
        {
            d.Error = $"Could not send the edits to GitHub: {ex.Message}";
            return false;
        }
        finally
        {
            d.IsBusy = false;
            d.Progress = null;
        }
    }
}
