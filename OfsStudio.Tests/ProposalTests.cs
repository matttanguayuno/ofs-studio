using Ofs.Core;
using Ofs.Core.Compare;
using Ofs.Core.GitHub;
using Ofs.Core.Samples;
using Ofs.Core.Workspace;

namespace OfsStudio.Tests;

/// <summary>Proposing edits made in OFS Studio as a pull request (against an in-memory fake of GitHub).</summary>
public class ProposalTests
{
    private const string Token = "tok";

    private static FakeGitHub Repo(bool canPush = true)
    {
        var gh = new FakeGitHub { AcceptedToken = Token, CanPush = canPush };
        var main = SampleCatalog.Load("acme-engineering").Files.ToDictionary(f => "factories/acme/" + f.Path, f => f.Text);
        main["README.md"] = "# repo";
        main["factories/acme/scripts/setup.sh"] = "#!/bin/sh\necho hi\n";
        gh.Modes["factories/acme/scripts/setup.sh"] = "100755";
        gh.Branches["main"] = main;
        gh.Branches["factory/rename-hotfix"] = new Dictionary<string, string>(main)
        {
            ["factories/acme/factory.yaml"] = main["factories/acme/factory.yaml"].Replace("displayName: Crash hotfix", "displayName: Hotfix"),
        };
        gh.Pulls[7] = ("factory/rename-hotfix", "main", "Rename the hotfix stage");
        return gh;
    }

    private static GitHubClient Client(FakeGitHub gh, string? token = Token) => new(new HttpClient(gh), token, FakeGitHub.Api, FakeGitHub.Raw);

    private static async Task<(GitHubSource Source, GitHubTree Tree, FactoryWorkspace Ws)> Open(FakeGitHub gh, string branch)
    {
        var source = await GitHubSource.OpenAsync(Client(gh, null), "acme", "factory");
        var tree = await source.GetTreeAsync(await source.ResolveAsync(branch));
        return (source, tree, await source.LoadAsync(tree, "factories/acme"));
    }

    private static void Edit(FactoryWorkspace ws)
    {
        var yaml = ws.FactoryYaml!;
        yaml.Text = yaml.Text.Replace("displayName: Write spec", "displayName: Sort the request");
        ws.Get("scripts/setup.sh")!.Text = "#!/bin/sh\necho hello\n";
        ws.Add("skills/style/SKILL.md", "---\nname: style\ndescription: House style.\n---\nWrite plainly.\n", isNew: true);
    }

    private static FactoryComparison Changes(FactoryWorkspace ws) =>
        FactoryComparison.Compare(FactoryAnalyzer.Analyze(ws.SavedCopy()).Model, FactoryAnalyzer.Analyze(ws).Model);

    [Test]
    public async Task Proposes_edits_as_a_new_pull_request_on_a_new_branch()
    {
        var gh = Repo();
        var (source, tree, ws) = await Open(gh, "main");
        Edit(ws);

        var files = GitHubProposal.ChangesOf(ws, "factories/acme", tree);
        files.Select(f => f.Path).Should().BeEquivalentTo(["factories/acme/factory.yaml", "factories/acme/scripts/setup.sh", "factories/acme/skills/style/SKILL.md"]);
        files.Single(f => f.Path.EndsWith("setup.sh")).Mode.Should().Be("100755", "a script stays runnable");

        var cmp = Changes(ws);
        var title = GitHubProposal.SuggestTitle(cmp, ws.DisplayName);
        var body = GitHubProposal.Body("Clearer names.", cmp, files);
        body.Should().StartWith("Clearer names.").And.Contain("OFS Studio").And.Contain("`factories/acme/factory.yaml`");

        var writer = Client(gh);
        var plan = await GitHubProposal.PlanAsync(writer, "acme", "factory", "main", source.Branches.Select(b => b.Name).ToList(), null);
        plan.Should().BeEquivalentTo(new { BaseBranch = "main", NeedsFork = false, AddTo = (GitHubPull?)null }, o => o.ExcludingMissingMembers());

        var result = await GitHubProposal.SubmitAsync(writer, plan, tree.CommitSha, files, title, body, addToExisting: false);

        result.AddedToExisting.Should().BeFalse();
        result.Branch.Should().StartWith("ofs-studio/");
        result.HeadRepo.Should().Be("acme/factory");
        var branch = gh.Branches[result.Branch];
        branch["factories/acme/factory.yaml"].Should().Contain("displayName: Sort the request");
        branch["factories/acme/skills/style/SKILL.md"].Should().Contain("Write plainly.");
        branch["README.md"].Should().Be("# repo", "files outside the factory are kept");
        gh.Branches["main"]["factories/acme/factory.yaml"].Should().NotContain("Sort the request", "nothing changes until the pull request is merged");
        gh.Commits[result.CommitSha].Parent.Should().Be(tree.CommitSha);
        gh.Commits[result.CommitSha].Message.Should().StartWith(title);

        var opened = gh.PullRequestsOpened.Should().ContainSingle().Subject;
        ((string)opened["base"]!).Should().Be("main");
        ((string)opened["head"]!).Should().Be(result.Branch);
        result.Pull.Number.Should().Be(8);
        result.Pull.HtmlUrl.Should().Be("https://github.com/acme/factory/pull/8");

        // The same title again gets a branch of its own.
        var again = await GitHubProposal.SubmitAsync(writer, plan, tree.CommitSha, files, title, body, addToExisting: false);
        again.Branch.Should().Be(result.Branch + "-2");
    }

    [Test]
    public async Task Adds_edits_to_the_pull_request_they_came_from()
    {
        var gh = Repo();
        var (source, _, ws) = await Open(gh, "factory/rename-hotfix");
        var pull = await Client(gh).GetPullAsync("acme", "factory", 7);
        pull.HeadRepo.Should().Be("acme/factory");
        Edit(ws);
        var files = GitHubProposal.ChangesOf(ws, "factories/acme");

        var writer = Client(gh);
        var plan = await GitHubProposal.PlanAsync(writer, "acme", "factory", pull.HeadRef, source.Branches.Select(b => b.Name).ToList(), pull);
        plan.AddTo.Should().Be(pull);
        plan.BaseBranch.Should().Be("factory/rename-hotfix", "a new pull request would hold only the edits");

        var result = await GitHubProposal.SubmitAsync(writer, plan, pull.HeadSha, files, "Rename triage", "", addToExisting: true);

        result.AddedToExisting.Should().BeTrue();
        result.Pull.Number.Should().Be(7);
        result.Pull.HeadSha.Should().Be(result.CommitSha);
        gh.Branches["factory/rename-hotfix"]["factories/acme/factory.yaml"].Should().Contain("displayName: Sort the request").And.Contain("displayName: Hotfix");
        gh.PullRequestsOpened.Should().BeEmpty();

        // Edits made on the version before that commit can't be added on top of it.
        var stale = async () => await GitHubProposal.SubmitAsync(writer, plan, pull.HeadSha, files, "Again", "", addToExisting: true);
        (await stale.Should().ThrowAsync<GitHubException>()).Which.Message.Should().Contain("got new commits");
    }

    [Test]
    public async Task Without_write_access_proposes_from_the_token_owners_fork()
    {
        var gh = Repo(canPush: false);
        var (source, tree, ws) = await Open(gh, "main");
        Edit(ws);
        var writer = Client(gh);

        var plan = await GitHubProposal.PlanAsync(writer, "acme", "factory", "main", source.Branches.Select(b => b.Name).ToList(), null);
        plan.NeedsFork.Should().BeTrue();
        var fromPull = await GitHubProposal.PlanAsync(writer, "acme", "factory", "factory/rename-hotfix", source.Branches.Select(b => b.Name).ToList(),
            await writer.GetPullAsync("acme", "factory", 7));
        fromPull.AddTo.Should().BeNull("the token can't push to that branch");

        var progress = new List<string>();
        var result = await GitHubProposal.SubmitAsync(writer, plan, tree.CommitSha, GitHubProposal.ChangesOf(ws, "factories/acme", tree), "Rename triage", "",
            addToExisting: false, new SyncProgress(progress));

        gh.Forked.Should().BeTrue();
        result.HeadRepo.Should().Be("me/factory");
        ((string)gh.PullRequestsOpened.Single()["head"]!).Should().Be($"me:{result.Branch}");
        gh.Branches[$"me:{result.Branch}"]["factories/acme/factory.yaml"].Should().Contain("Sort the request");
        progress.Should().Contain(p => p.Contains("your own copy"));
    }

    [Test]
    public async Task Says_a_token_is_needed()
    {
        var gh = Repo();
        var (source, tree, ws) = await Open(gh, "main");
        Edit(ws);
        var reader = Client(gh, null);
        var plan = await GitHubProposal.PlanAsync(reader, "acme", "factory", "main", source.Branches.Select(b => b.Name).ToList(), null);

        var act = async () => await GitHubProposal.SubmitAsync(reader, plan, tree.CommitSha, GitHubProposal.ChangesOf(ws, "factories/acme"), "x", "", false);

        (await act.Should().ThrowAsync<GitHubException>()).Which.Message.Should().Contain("token");
    }

    [Test]
    public void Suggests_a_title_and_a_branch_name()
    {
        var before = SampleCatalog.Load("quickstart");
        var after = SampleCatalog.Load("quickstart");
        after.FactoryYaml!.Text = after.FactoryYaml.Text + "\n# a comment\n";
        GitHubProposal.SuggestTitle(FactoryComparison.Compare(FactoryAnalyzer.Analyze(before).Model, FactoryAnalyzer.Analyze(after).Model), "quickstart")
            .Should().NotBeNullOrWhiteSpace();
        GitHubProposal.SuggestTitle(null, "acme").Should().Be("Update the acme factory");

        // Removing a stage reroutes the paths around it: the title names the stage alone.
        var removed = SampleCatalog.Load("acme-engineering");
        var yaml = removed.FactoryYaml!;
        var start = yaml.Text.IndexOf("    hotfix:", StringComparison.Ordinal);
        var end = yaml.Text.IndexOf("\n    ", start + 12, StringComparison.Ordinal);
        while (end > 0 && yaml.Text[end + 5] == ' ') end = yaml.Text.IndexOf("\n    ", end + 5, StringComparison.Ordinal);
        yaml.Text = yaml.Text.Remove(start, end + 1 - start);
        var cmp = FactoryComparison.Compare(FactoryAnalyzer.Analyze(SampleCatalog.Load("acme-engineering")).Model, FactoryAnalyzer.Analyze(removed).Model);
        GitHubProposal.SuggestTitle(cmp, "acme").Should().Be("Removed stage Crash hotfix");
        GitHubProposal.BranchNameFor("Added stage Accessibility check").Should().Be("ofs-studio/added-stage-accessibility-check");
        GitHubProposal.BranchNameFor("!!!").Should().Be("ofs-studio/edits");
    }

    [Test]
    public void A_saved_copy_leaves_out_edits_and_new_files()
    {
        var ws = SampleCatalog.Load("quickstart");
        var original = ws.FactoryYaml!.Text;
        ws.FactoryYaml.Text = original + "\n# edit\n";
        ws.Add("notes.md", "new", isNew: true);

        var copy = ws.SavedCopy();

        copy.FactoryYaml!.Text.Should().Be(original);
        copy.Contains("notes.md").Should().BeFalse();
        copy.Files.Should().HaveCount(ws.Files.Count - 1);
    }

    /// <summary>Reports at once, on the same thread (Progress&lt;T&gt; posts to a thread pool).</summary>
    private sealed class SyncProgress(List<string> list) : IProgress<string>
    {
        public void Report(string value) => list.Add(value);
    }
}
