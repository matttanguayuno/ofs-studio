using Ofs.Core;
using Ofs.Core.GitHub;
using Ofs.Core.Samples;

namespace OfsStudio.Tests;

public class GitHubTests
{
    private static Dictionary<string, string> Sample(string id, string prefix = "") =>
        SampleCatalog.Load(id).Files.ToDictionary(f => prefix + f.Path, f => f.Text);

    private static FakeGitHub TwoFactories()
    {
        var gh = new FakeGitHub();
        var main = Sample("acme-engineering", "factories/acme/");
        foreach (var (k, v) in Sample("quickstart", "factories/quick/")) main[k] = v;
        main["README.md"] = "# repo";
        main["factories/acme/assets/logo.png"] = "binary\0data";
        gh.Branches["main"] = main;
        var feature = new Dictionary<string, string>(main)
        {
            ["factories/acme/factory.yaml"] = main["factories/acme/factory.yaml"].Replace("displayName: Crash hotfix", "displayName: Hotfix"),
        };
        gh.Branches["factory/rename-hotfix"] = feature;
        gh.Pulls[7] = ("factory/rename-hotfix", "main", "Rename the hotfix stage");
        return gh;
    }

    private static GitHubClient Client(FakeGitHub gh, string? token = null) => new(new HttpClient(gh), token, FakeGitHub.Api, FakeGitHub.Raw);

    [TestCase("acme/factory", "acme", "factory", null, null)]
    [TestCase("https://github.com/acme/factory", "acme", "factory", null, null)]
    [TestCase("github.com/acme/factory.git", "acme", "factory", null, null)]
    [TestCase("https://www.github.com/acme/factory/", "acme", "factory", null, null)]
    [TestCase("https://github.com/acme/factory/tree/factory/fix-x/examples/linear", "acme", "factory", "factory/fix-x/examples/linear", null)]
    [TestCase("https://github.com/acme/factory/blob/main/examples/linear/factory.yaml", "acme", "factory", "main/examples/linear", null)]
    [TestCase("https://github.com/acme/factory/pull/42/files", "acme", "factory", null, 42)]
    [TestCase("https://github.com/acme/factory/issues", "acme", "factory", null, null)]
    public void Parses_links(string input, string owner, string repo, string? refAndPath, int? pull)
    {
        GitHubLink.TryParse(input, out var link, out var error).Should().BeTrue(error);
        link.Owner.Should().Be(owner);
        link.Repo.Should().Be(repo);
        link.RefAndPath.Should().Be(refAndPath);
        link.PullNumber.Should().Be(pull);
    }

    [TestCase("")]
    [TestCase("factory")]
    [TestCase("https://gitlab.com/acme/factory")]
    [TestCase("acme/fac tory")]
    public void Rejects_what_is_not_a_repository(string input)
    {
        GitHubLink.TryParse(input, out _, out var error).Should().BeFalse();
        error.Should().NotBeEmpty();
    }

    [Test]
    public async Task Opens_a_factory_in_a_subfolder()
    {
        var gh = TwoFactories();
        var source = await GitHubSource.OpenAsync(Client(gh), "acme", "factory");
        source.Branches.Select(b => b.Name).Should().Equal("main", "factory/rename-hotfix");

        var tree = await source.GetTreeAsync(await source.ResolveAsync("main"));
        tree.FactoryRoots.Should().Equal("factories/acme", "factories/quick");

        var ws = await source.LoadAsync(tree, "factories/acme");
        ws.DisplayName.Should().Be("acme");
        ws.FactoryYaml.Should().NotBeNull();
        ws.Get("workers/implementer/worker.md").Should().NotBeNull();
        ws.Files.Should().NotContain(f => f.Path.StartsWith("factories/") || f.Path.EndsWith(".png"));
        FactoryAnalyzer.Analyze(ws).ErrorCount.Should().Be(0);
        gh.Requests.Should().Contain(r => r.StartsWith(FakeGitHub.Raw), "public files come from the raw host");
    }

    [Test]
    public async Task Splits_branch_names_with_slashes_from_folders()
    {
        var source = await GitHubSource.OpenAsync(Client(TwoFactories()), "acme", "factory");
        source.SplitRefAndPath("factory/rename-hotfix/factories/acme").Should().Be(("factory/rename-hotfix", "factories/acme"));
        source.SplitRefAndPath("main").Should().Be(("main", ""));
        source.SplitRefAndPath("v1.2/factories/quick").Should().Be(("v1.2", "factories/quick"));
    }

    [Test]
    public async Task Finds_the_factory_for_a_folder()
    {
        var source = await GitHubSource.OpenAsync(Client(TwoFactories()), "acme", "factory");
        var tree = await source.GetTreeAsync(await source.ResolveAsync("main"));
        GitHubSource.RootsFor(tree, null).Should().HaveCount(2);
        GitHubSource.RootsFor(tree, "factories").Should().HaveCount(2);
        GitHubSource.RootsFor(tree, "factories/quick").Should().Equal("factories/quick");
        GitHubSource.RootsFor(tree, "factories/acme/workers/foreman").Should().Equal("factories/acme");
        GitHubSource.RootsFor(tree, "docs").Should().BeEmpty();
    }

    [Test]
    public async Task Reads_a_pull_request()
    {
        var gh = TwoFactories();
        var pr = await Client(gh).GetPullAsync("acme", "factory", 7);
        pr.HeadRef.Should().Be("factory/rename-hotfix");
        pr.BaseRef.Should().Be("main");
        pr.HeadSha.Should().Be(gh.CommitOf("factory/rename-hotfix"));
    }

    [Test]
    public async Task Private_repository_needs_a_token()
    {
        var gh = new FakeGitHub { IsPrivate = true, AcceptedToken = "secret" };
        gh.Branches["main"] = Sample("quickstart");

        var act = () => GitHubSource.OpenAsync(Client(gh), "acme", "factory");
        (await act.Should().ThrowAsync<GitHubException>()).Which.TokenMightHelp.Should().BeTrue();

        var source = await GitHubSource.OpenAsync(Client(gh, "secret"), "acme", "factory");
        var ws = await source.LoadAsync(await source.GetTreeAsync(await source.ResolveAsync("main")), "");
        ws.FactoryYaml.Should().NotBeNull();
        gh.Requests.Should().NotContain(r => r.StartsWith(FakeGitHub.Raw), "with a token, files come from the API");

        var wrong = () => GitHubSource.OpenAsync(Client(gh, "nope"), "acme", "factory");
        (await wrong.Should().ThrowAsync<GitHubException>()).Which.Message.Should().Contain("did not accept the token");
    }

    [Test]
    public async Task Rate_limit_is_explained()
    {
        var gh = TwoFactories();
        gh.RateLimited = true;
        var act = () => GitHubSource.OpenAsync(Client(gh), "acme", "factory");
        var ex = (await act.Should().ThrowAsync<GitHubException>()).Which;
        ex.Message.Should().Contain("60 requests an hour");
        ex.TokenMightHelp.Should().BeTrue();
        ex.IsRateLimited.Should().BeTrue();
    }

    [Test]
    public async Task Missing_factory_is_reported()
    {
        var gh = new FakeGitHub();
        gh.Branches["main"] = new() { ["README.md"] = "nothing here" };
        var source = await GitHubSource.OpenAsync(Client(gh), "acme", "factory");
        var tree = await source.GetTreeAsync(await source.ResolveAsync("main"));
        tree.FactoryRoots.Should().BeEmpty();
        var act = () => source.LoadAsync(tree, "");
        await act.Should().ThrowAsync<GitHubException>().WithMessage("*no factory.yaml*");
    }

    [Test]
    public async Task Compares_a_branch_with_where_it_started()
    {
        var gh = TwoFactories();

        // main moved on after the branch was made: the branch is compared with the old main, not the new one.
        gh.Branches["old-main"] = new Dictionary<string, string>(gh.Branches["main"]);
        gh.Branches["main"]["README.md"] = "# repo, updated on main later";
        gh.ForkedFrom["factory/rename-hotfix"] = "old-main";
        var source = await GitHubSource.OpenAsync(Client(gh), "acme", "factory");
        var head = gh.CommitOf("factory/rename-hotfix");

        var (sha, isForkPoint) = await source.CompareBaseAsync("main", head);
        sha.Should().Be(gh.CommitOf("old-main"));
        isForkPoint.Should().BeTrue();

        // Comparing a branch with itself, or with a branch it has not moved away from, uses that branch's tip.
        (await source.CompareBaseAsync("factory/rename-hotfix", head)).Should().Be((head, false));
        gh.ForkedFrom.Clear();
        (await source.CompareBaseAsync("main", head)).Should().Be((gh.CommitOf("main"), false));
    }

    [Test]
    public async Task Finds_the_factories_a_branch_changes()
    {
        var gh = TwoFactories();
        var source = await GitHubSource.OpenAsync(Client(gh), "acme", "factory");
        var main = await source.GetTreeAsync(gh.CommitOf("main"));
        var branch = await source.GetTreeAsync(gh.CommitOf("factory/rename-hotfix"));
        GitHubSource.ChangedRoots(branch, main, branch.FactoryRoots).Should().Equal("factories/acme");
        GitHubSource.ChangedRoots(main, main, main.FactoryRoots).Should().BeEmpty();
    }
}
