using System.Text.RegularExpressions;
using Ofs.Core;
using Ofs.Core.Checking;
using Ofs.Core.Samples;
using Ofs.Core.Sharing;

namespace OfsStudio.Tests;

/// <summary>The factory checker behind the GitHub Action: finding factories, checking them, and the report.</summary>
public class CheckerTests
{
    private string _root = "";

    [SetUp]
    public void SetUp() => _root = Directory.CreateTempSubdirectory("ofs-check-").FullName;

    [TearDown]
    public void TearDown() => Directory.Delete(_root, true);

    private string Repo(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    private static void Sample(string id, string repo, string folder) => SampleCatalog.Load(id).SaveToDirectory(Path.Combine(repo, folder), all: true);

    private static void Edit(string repo, string path, Func<string, string> change)
    {
        var full = Path.Combine(repo, path);
        var text = File.ReadAllText(full);
        var changed = change(text);
        changed.Should().NotBe(text, $"the test meant to change {path}");
        File.WriteAllText(full, changed);
    }

    /// <summary>The full example with a security review added after Build &amp; review, and the hotfix stage removed.</summary>
    private static void AddSecurityRemoveHotfix(string repo, string folder) => Edit(repo, $"{folder}/factory.yaml", text =>
    {
        text = text.Replace("""
                          when: The current head is approved.
                  to: handoff

            """.Replace("\r", ""), """
                          when: The current head is approved.
                  to: security
                security:
                  displayName: Security review
                  worker: reviewer
                  prompt: Check the pull request for secrets.
                  to: handoff

            """.Replace("\r", ""));
        return Regex.Replace(text, @"\n    hotfix:\n(      .*\n)+", "\n");
    });

    [Test]
    public void Finds_every_folder_with_a_factory_yaml_and_skips_tool_folders()
    {
        var repo = Repo("repo");
        foreach (var dir in new[] { "a", "b/c", "node_modules/x", ".hidden", "d/bin/e" })
        {
            Directory.CreateDirectory(Path.Combine(repo, dir));
            File.WriteAllText(Path.Combine(repo, dir, "factory.yaml"), "name: x\n");
        }

        FactoryChecker.FindFactories(repo).Should().Equal("a", "b/c");
        FactoryChecker.FindFactories(repo, "b").Should().Equal("b/c");
        FactoryChecker.FindFactories(repo, "missing").Should().BeEmpty();
    }

    [Test]
    public async Task A_valid_factory_passes_without_a_base()
    {
        var repo = Repo("repo");
        Sample("acme-engineering", repo, "factory");

        var result = await FactoryChecker.CheckAsync(repo, ["."]);

        result.Should().ContainSingle();
        result[0].Folder.Should().Be("factory");
        result[0].ErrorCount.Should().Be(0);
        result[0].Comparison.Should().BeNull();
        result[0].IsNew.Should().BeFalse("without a base there is nothing to be new against");
        CheckReport.Headline(result).Should().Be("✅ **The factory is valid.**");
        var md = CheckReport.Markdown(result);
        md.Should().StartWith(CheckReport.Marker);
        md.Should().NotContain("```mermaid", "there is nothing to compare, so no diagram");
    }

    [Test]
    public async Task Compares_with_the_base_and_draws_what_changed()
    {
        var (head, @base) = (Repo("head"), Repo("base"));
        Sample("acme-engineering", head, "factories/acme");
        Sample("acme-engineering", @base, "factories/acme");
        AddSecurityRemoveHotfix(head, "factories/acme");

        var result = await FactoryChecker.CheckAsync(head, ["."], @base);

        var f = result.Should().ContainSingle().Subject;
        f.Comparison!.Items.Select(i => i.Title).Should().Contain(["Added stage Security review", "Removed stage Crash hotfix"]);

        // The sentry-crash automation still starts the removed stage: an error, on its file and line.
        f.Problems.Should().ContainSingle(d => d.Severity == Severity.Error).Which.FilePath.Should().Be("automations/sentry-crash/automation.md");
        CheckReport.Headline(result).Should().Contain("1 error");

        var md = CheckReport.Markdown(result, new ReportOptions { FileLinkBase = "https://github.com/o/r/blob/abc/" });
        md.Should().Contain("```mermaid\nflowchart TD");
        md.Should().Contain("Security review<br/>reviewer · new");
        md.Should().Contain("Crash hotfix<br/>implementer · removed");
        md.Should().MatchRegex(@"class s\d+ added");
        md.Should().Contain("Build #38; review", "an ampersand is written as a Mermaid character code");
        md.Should().Contain("(https://github.com/o/r/blob/abc/factories/acme/automations/sentry-crash/automation.md#L3)");
        md.Should().Contain("🟩 Added stage Security review");
    }

    [Test]
    public async Task Links_each_factory_to_OFS_Studio_and_stays_under_the_comment_limit()
    {
        var (head, @base) = (Repo("head"), Repo("base"));
        Sample("acme-engineering", head, "factories/acme");
        Sample("acme-engineering", @base, "factories/acme");
        AddSecurityRemoveHotfix(head, "factories/acme");
        var result = await FactoryChecker.CheckAsync(head, ["."], @base);
        const string pull = "https://github.com/o/r/pull/7";

        CheckReport.StudioLinkTo(pull, "factories/acme").Should().Be(
            $"{CheckReport.StudioUrl}?open=https%3A%2F%2Fgithub.com%2Fo%2Fr%2Fpull%2F7&factory=factories%2Facme");
        var md = CheckReport.Markdown(result, new ReportOptions { StudioLink = f => CheckReport.StudioLinkTo(pull, f.Folder) });
        md.Should().Contain("[See the changes in OFS Studio](https://matttanguayuno.github.io/ofs-studio/?open=");

        // GitHub refuses comments over 65,536 characters: a long report drops its diagrams first.
        var full = CheckReport.Markdown(result);
        var shorter = CheckReport.Markdown(result, new ReportOptions { MaxLength = full.Length - 1 });
        shorter.Should().NotContain("```mermaid").And.Contain("🟩 Added stage Security review");
        shorter.Length.Should().BeLessThan(full.Length);
        CheckReport.Markdown(result, new ReportOptions { MaxLength = 300 }).Should().EndWith("GitHub limits the length of a comment.");
    }

    [Test]
    public async Task Reports_new_and_removed_factories()
    {
        var (head, @base) = (Repo("head"), Repo("base"));
        Sample("acme-engineering", head, "new-one");
        Sample("quickstart", @base, "old-one");

        var result = await FactoryChecker.CheckAsync(head, ["."], @base);

        result.Select(f => (f.Folder, f.IsNew, f.IsRemoved)).Should().BeEquivalentTo([("new-one", true, false), ("old-one", false, true)]);
        var md = CheckReport.Markdown(result);
        md.Should().Contain("This factory is new.");
        md.Should().Contain("#### Its blueprint", "a new factory shows its blueprint");
        md.Should().Contain("This factory was removed.");
        CheckReport.Markdown(result, new ReportOptions { StudioLink = f => CheckReport.StudioLinkTo("https://github.com/o/r/pull/7", f.Folder) })
            .Should().Contain("factory=new-one").And.NotContain("factory=old-one", "a removed factory has nothing to open");
    }

    [Test]
    public async Task Annotations_put_each_problem_on_its_file_in_the_repository()
    {
        var repo = Repo("repo");
        Sample("needs-fixes", repo, "broken");

        var f = (await FactoryChecker.CheckAsync(repo, ["broken"])).Single();
        var lines = CheckReport.Annotations(f).ToList();

        f.ErrorCount.Should().BeGreaterThan(0);
        lines.Should().HaveCount(f.Problems.Count(d => d.Severity != Severity.Info));
        lines.Should().AllSatisfy(l => l.Should().MatchRegex(@"^::(error|warning) file=broken/"));
        lines.Should().Contain(l => l.Contains("title=Factory check%3A "), "a colon in a property is escaped");
    }

    [Test]
    public async Task Borrowed_parts_are_read_and_their_problems_point_at_factory_yaml()
    {
        var repo = Repo("repo");
        var source = Path.Combine(TestContext.CurrentContext.TestDirectory, "Data", "contoso-field");
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(repo, "contoso", Path.GetRelativePath(source, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }

        var parts = Path.Combine(TestContext.CurrentContext.TestDirectory, "Data", "uno-parts");
        var files = Directory.EnumerateFiles(parts, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(parts, f).Replace('\\', '/'), File.ReadAllText, StringComparer.Ordinal);
        var reads = 0;
        Task<SharedSource> Borrow(ImportSpec spec, CancellationToken ct)
        {
            Interlocked.Increment(ref reads);
            return Task.FromResult(new SharedSource("matttanguayuno", "factory-components", "main", null, null, files));
        }

        var f = (await FactoryChecker.CheckAsync(repo, ["."], borrow: Borrow)).Single();

        reads.Should().BeGreaterThan(0);
        f.ErrorCount.Should().Be(0);
        f.After!.Model.Blueprint!.Root.IsOpaque.Should().BeFalse("the borrowed blueprint was read");

        // Unread, the same factory still checks; a problem in a borrowed file is attached to factory.yaml.
        var unread = (await FactoryChecker.CheckAsync(repo, ["."], borrow: (_, _) => throw new HttpRequestException("offline"))).Single();
        unread.Problems.Should().NotBeEmpty();
        CheckReport.Annotations(unread).Should().AllSatisfy(l => l.Should().Contain("file=contoso/"));
    }
}
