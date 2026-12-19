using Ofs.Core;
using Ofs.Core.GitHub;
using Ofs.Core.Parts;

namespace OfsStudio.Tests;

public class PartsLibraryTests
{
    private static readonly string DataRoot = Path.Combine(TestContext.CurrentContext.TestDirectory, "Data", "uno-parts");

    /// <summary>The Uno parts library's files, keyed by path from the repository root.</summary>
    private static Dictionary<string, string> UnoParts() =>
        Directory.EnumerateFiles(DataRoot, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(DataRoot, f).Replace('\\', '/'), File.ReadAllText, StringComparer.Ordinal);

    private static PartsLibrary Library() => PartsLibrary.Parse("matttanguayuno", "factory-components", UnoParts());

    [Test]
    public void Packs_and_parts_are_read_from_the_manifest()
    {
        var lib = Library();
        lib.Title.Should().Be("Uno Platform factory components");
        lib.Description.Should().StartWith("Ready-made parts");
        lib.Packs.Select(p => p.Title).Should().Equal("App factory", "Build & check", "Weekly Uno update");

        var app = lib.Packs[0];
        app.Summary.Should().Be("1 flow · 5 workers · 3 machines · 1 grader · 1 skill");
        app.CanOpen.Should().BeTrue();
        app.Description.Should().StartWith("The whole flow for UI changes.");
        lib.Packs[2].CanOpen.Should().BeFalse("an automation alone has no flow");

        // Each part is listed once, though two packs select it.
        lib.Parts.Should().HaveCount(13);
        lib.Parts.Select(p => p.Kind).Should().BeInAscendingOrder();
    }

    [Test]
    public void Parts_say_what_they_are_in_plain_words()
    {
        var lib = Library();
        LibraryPart Part(PartKind kind, string name) => lib.Parts.Single(p => p.Kind == kind && p.Name == name);

        var flow = Part(PartKind.Flow, "app-factory");
        flow.Description.Should().StartWith("The whole flow for an Uno Platform app").And.EndWith(".");
        flow.Facts.Should().Equal("8 stages", "Led by foreman");

        Part(PartKind.Worker, "foreman").Facts.Should().Contain("Foreman: runs the factory");
        Part(PartKind.Worker, "ios-verifier").Facts.Should().Contain(["Checks the work", "Runs on macos"]);
        Part(PartKind.Runner, "linux").Facts.Should().Equal("Linux", "8 CPUs · 16 GB", "Has a screen");
        Part(PartKind.Scorer, "ui-quality").Facts.Should().Contain("Grades make-change");
        Part(PartKind.Automation, "weekly-uno-update").Facts.Should().Equal("On a schedule", "Starts at change");
        Part(PartKind.Skill, "uno-app-checks").Description.Should().NotBeEmpty();

        lib.PartUrl(Part(PartKind.Worker, "foreman")).Should().Be("https://github.com/matttanguayuno/factory-components/tree/main/workers/foreman");
        lib.PartUrl(Part(PartKind.Runner, "linux")).Should().Be("https://github.com/matttanguayuno/factory-components/blob/main/runners/linux.yaml");
    }

    [TestCase("app-factory")]
    [TestCase("build-and-check")]
    public void An_opened_pack_is_a_valid_factory(string pack)
    {
        var ws = Library().OpenPack(pack);
        var result = FactoryAnalyzer.Analyze(ws);
        result.Diagnostics.Where(d => d.Severity != Severity.Info).Should().BeEmpty(string.Join("\n", result.Diagnostics));
        result.Model.Foreman.Should().NotBeNull("a pack without a foreman gets the library's");
        result.Model.Blueprint.Should().NotBeNull();

        ws.Get("README.md")!.Text.Should().Contain("source: matttanguayuno/factory-components");
        ws.Files.Where(f => f.Path.StartsWith("workers/", StringComparison.Ordinal))
            .Should().OnlyContain(f => !f.Text.Contains("<slot"), "a copied worker has nothing to fill a slot");
    }

    [Test]
    public void The_app_factory_pack_opens_with_every_part()
    {
        var ws = Library().OpenPack("app-factory");
        ws.DisplayName.Should().Be("App factory");
        ws.Files.Select(f => f.Path).Should().Contain([
            "factory.yaml", "workers/foreman/worker.md", "workers/windows-verifier/worker.md", "runners/macos.yaml",
            "scorers/ui-quality/scorer.md", "skills/uno-app-checks/SKILL.md",
        ]);
        var factory = ws.Get("factory.yaml")!.Text;
        factory.Should().Contain("name: app-factory").And.Contain("blueprint:\n  worker: foreman\n");
        factory.Should().NotContain("extends: uno/app-factory", "the comment on how to borrow the flow is dropped");

        var act = () => Library().OpenPack("weekly-uno-update");
        act.Should().Throw<InvalidOperationException>();
    }

    [Test]
    public void The_import_file_borrows_the_packs()
    {
        Library().ImportFile(["app-factory", "weekly-uno-update"]).Should().Be(
            "# Borrow parts from Uno Platform factory components.\nsource: matttanguayuno/factory-components\nbundles:\n  - app-factory\n  - weekly-uno-update\n");
    }

    [Test]
    public async Task The_library_is_read_from_GitHub_with_three_API_requests()
    {
        var gh = new FakeGitHub { Owner = "matttanguayuno", Repo = "factory-components" };
        var files = UnoParts();
        files["README.md"] = "# parts";
        files["docs/example-factory.png"] = "binary\0data";
        gh.Branches["main"] = files;
        var client = new GitHubClient(new HttpClient(gh), null, FakeGitHub.Api, FakeGitHub.Raw);

        var lib = await PartsLibrary.LoadAsync(client);

        lib.Packs.Should().HaveCount(3);
        lib.Files.Keys.Should().NotContain(["README.md", "docs/example-factory.png"], "only the manifest and the parts are read");
        gh.Requests.Count(r => r.StartsWith(FakeGitHub.Api, StringComparison.Ordinal)).Should().Be(3);
    }

    [Test]
    public async Task A_repository_without_a_manifest_is_not_a_library()
    {
        var gh = new FakeGitHub { Owner = "acme", Repo = "app" };
        gh.Branches["main"] = new() { ["README.md"] = "# app" };
        var client = new GitHubClient(new HttpClient(gh), null, FakeGitHub.Api, FakeGitHub.Raw);

        var act = () => PartsLibrary.LoadAsync(client, "acme", "app");
        (await act.Should().ThrowAsync<GitHubException>()).WithMessage("*not a parts library*");
    }
}
