using Ofs.Core;
using Ofs.Core.GitHub;
using Ofs.Core.Graph;
using Ofs.Core.Model;
using Ofs.Core.Sharing;
using Ofs.Core.Workspace;
using Ofs.Core.Yaml;

namespace OfsStudio.Tests;

/// <summary>Borrowed parts (SPEC §4.1): imports, extends, shared blueprints and materialization.</summary>
public class SharedPartsTests
{
    private static string Data(string name) => Path.Combine(TestContext.CurrentContext.TestDirectory, "Data", name);

    private static Dictionary<string, string> Files(string name)
    {
        var root = Data(name);
        return Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText, StringComparer.Ordinal);
    }

    private static SharedSource UnoSource() => new("matttanguayuno", "factory-components", "main", null, null, Files("uno-parts"));

    /// <summary>Loads the Uno parts for every import of <paramref name="ws"/>, without the network.</summary>
    private static FactoryWorkspace WithUnoParts(FactoryWorkspace ws)
    {
        ws.Shared = SharedParts.LoadAsync(ws, (_, _) => Task.FromResult(UnoSource())).GetAwaiter().GetResult();
        return ws;
    }

    private static FactoryWorkspace Contoso() => FactoryWorkspace.LoadDirectory(Data("contoso-field"));

    private static FactoryWorkspace Factory(string factoryYaml, string import, params (string Path, string Text)[] files)
    {
        var ws = new FactoryWorkspace("test");
        ws.Add("factory.yaml", factoryYaml);
        ws.Add("imports/uno.yaml", import);
        foreach (var (path, text) in files) ws.Add(path, text);
        return ws;
    }

    private const string Head = "schemaVersion: \"0.2.0\"\nname: test\ncodeForges: [github]\nrepositories:\n  - owner: acme\n    name: app\nworkerDefaults:\n  model: auto\nscorerDefaults:\n  model: auto\n";

    private static string Problems(AnalysisResult r) => string.Join("\n", r.Diagnostics);

    [Test]
    public void Import_sources_are_read_in_both_forms()
    {
        ImportSpec Parse(string yaml) => ImportSpec.Parse("uno", ParsedYaml.Parse(yaml, "imports/uno.yaml").Root, out _)!;

        var a = Parse("source: github.com:acme/shared-components@v1.4.0\npath: parts/ui\nbundles: [app]\nworkers:\n  include: ['*']\n  exclude: [old]\n");
        (a.Host, a.Owner, a.Repo, a.Ref, a.Path).Should().Be(("github.com", "acme", "shared-components", "v1.4.0", "parts/ui"));
        a.IsGitHub.Should().BeTrue();
        a.Bundles.Should().Equal("app");
        a.Selectors["workers"].Exclude.Should().Equal("old");
        a.SourceLabel.Should().Be("acme/shared-components/parts/ui@v1.4.0");

        var b = Parse("source:\n  owner: group/sub\n  repo: parts\n  codeForge: gitlab\n  ref: 0123456789abcdef0123456789abcdef01234567\n");
        (b.Owner, b.Repo, b.IsGitHub, b.IsPinnedToCommit).Should().Be(("group/sub", "parts", false, true));

        Parse("source: gitlab.com:group/sub/parts").Owner.Should().Be("group/sub", "owner and repo split at the last /");
        ImportSpec.Parse("uno", ParsedYaml.Parse("bundles: [x]", "imports/uno.yaml").Root, out var problem).Should().BeNull();
        problem.Should().Contain("which repository");
    }

    [Test]
    public void Before_the_parts_load_the_borrowed_flow_is_not_shown_and_nothing_is_an_error()
    {
        var result = FactoryAnalyzer.Analyze(Contoso());
        result.ErrorCount.Should().Be(0, Problems(result));
        result.Model.Blueprint!.IsOpaque.Should().BeTrue();
        result.Model.HasUnresolvedShared.Should().BeTrue();
        result.Diagnostics.Should().Contain(d => d.Code == "shared-pending");
    }

    [Test]
    public void A_factory_that_borrows_the_whole_flow_is_drawn_with_its_own_workers()
    {
        var result = FactoryAnalyzer.Analyze(WithUnoParts(Contoso()));
        result.Diagnostics.Where(d => d.Severity != Severity.Info).Should().BeEmpty(Problems(result));
        var m = result.Model;
        m.HasUnresolvedShared.Should().BeFalse();

        // The flow: Uno's stages, done by the factory's own workers.
        var bp = m.Blueprint!;
        bp.IsOpaque.Should().BeFalse();
        bp.Root.IsBorrowed.Should().BeTrue();
        bp.Root.File.Should().Be("@uno/blueprints/app-factory.yaml");
        bp.Root.Worker.Should().Be("foreman");
        bp.Root.Stages.Select(s => s.Name).Should().Equal("triage", "change", "visual-review", "handoff");
        var change = bp.FindStage("change")!;
        change.Nested!.Worker.Should().Be("implementer");
        var ios = bp.FindStage("check-ios")!;
        (ios.Worker, ios.SharedWorker, ios.IsBorrowed, ios.File).Should().Be(("ios-verifier", "uno/ios-verifier", true, "@uno/blueprints/app-factory.yaml"));
        bp.FindStage("visual-review")!.Gates.Single().Name.Should().Be("visual_signoff");

        // Each local worker extends Uno's, so Uno's are not added again; the foreman's role comes from Uno's.
        m.Workers.Keys.Should().Equal("foreman", "implementer", "ios-verifier", "verifier", "windows-verifier");
        m.Foreman!.Name.Should().Be("foreman");
        m.Workers["ios-verifier"].BaseWorker!.Name.Should().Be("@uno/ios-verifier");
        m.Workers["ios-verifier"].Runner.Should().Be("uno/macos");
        m.Workers["ios-verifier"].Description.Should().StartWith("Runs the iOS version");

        // The machines, grader, weekly job and skill are borrowed as they are.
        m.Runners.Keys.Should().Equal("@uno/linux", "@uno/macos", "@uno/windows");
        m.FindRunner("uno/macos")!.IsBorrowed.Should().BeTrue();
        m.Scorers.Should().ContainSingle(s => s.IsBorrowed && s.Name == "UI Change Quality");
        m.Automations.Select(a => a.Name).Should().Equal("ui-issue", "@uno/weekly-uno-update");
        m.Skills.Should().ContainSingle(s => s.IsBorrowed && s.Name == "uno-app-checks");

        m.BorrowedFiles.Select(f => f.Path).Should().Contain(["@uno/blueprints/app-factory.yaml", "@uno/workers/foreman/worker.md", "@uno/runners/macos.yaml"]);
        m.BorrowedFiles.Should().OnlyContain(f => f.IsBorrowed && !f.IsDirty);
        m.Workspace.Files.Should().NotContain(f => f.IsBorrowed, "borrowed files are never saved with the factory");
        m.ResourceFor("@uno/workers/foreman/worker.md").Should().BeSameAs(m.Workers["foreman"].Base);

        // The map: workers on Uno's machines, the weekly job starting at a borrowed stage, the grader on make-change.
        var map = FactoryMap.Build(m);
        map.FindWorker("ios-verifier")!.Runner.Should().Be("uno/macos");
        map.FindRunner("uno/macos")!.Workers.Should().Equal("ios-verifier");
        map.Automations.Single(a => a.Model.IsBorrowed).Should().Match<MapAutomation>(a => a.Stage == "change" && a.Worker == "implementer" && !a.IsStageMissing);
        map.Checks.Single().Workers.Should().Equal("implementer");

        // The worker's settings show where each one comes from.
        EffectiveSettings.ForWorker(m, m.Workers["ios-verifier"]).Single(r => r.Setting == "runner").Source.Should().Be("@uno/workers/ios-verifier/worker.md");
    }

    [Test]
    public void Without_local_workers_the_borrowed_ones_are_added_as_alias_name()
    {
        var ws = WithUnoParts(Factory(Head + "blueprint:\n  extends: uno/app-factory\n", "source: matttanguayuno/factory-components\nbundles: [app-factory]\n"));
        var result = FactoryAnalyzer.Analyze(ws);
        result.Diagnostics.Where(d => d.Severity != Severity.Info).Should().BeEmpty(Problems(result));

        var m = result.Model;
        m.Workers.Keys.Should().Equal("@uno/foreman", "@uno/implementer", "@uno/ios-verifier", "@uno/verifier", "@uno/windows-verifier");
        m.Foreman!.Name.Should().Be("@uno/foreman");
        m.Blueprint!.Root.Worker.Should().Be("uno/foreman");
        m.Blueprint.FindStage("check-ios")!.Worker.Should().Be("uno/ios-verifier");
        m.FindWorker("uno/implementer")!.ShortName.Should().Be("implementer");
        FactoryMap.Build(m).FindWorker("@uno/ios-verifier")!.Stages.Select(s => s.Name).Should().Equal("check-ios");
    }

    [Test]
    public void A_stage_can_borrow_just_the_build_and_check_loop()
    {
        var factory = Head + """
            blueprint:
              worker: foreman
              start:
                to: plan
              stages:
                plan:
                  worker: foreman
                  prompt: Plan the change.
                  to: build
                build:
                  extends: uno/build-and-check
                  to: end
            """;
        var foreman = ("workers/foreman/worker.md", "---\nworkerRole: foreman\n---\nRun the factory.\n");
        var ws = WithUnoParts(Factory(factory, "source: matttanguayuno/factory-components\nbundles: [build-and-check]\n", foreman));
        var result = FactoryAnalyzer.Analyze(ws);
        result.Diagnostics.Where(d => d.Severity != Severity.Info).Should().BeEmpty(Problems(result));

        var build = result.Model.Blueprint!.FindStage("build")!;
        build.Kind.Should().Be(StageKind.Imported);
        build.IsBorrowed.Should().BeFalse("the wrapper stage is the factory's own");
        build.Nested!.IsBorrowed.Should().BeTrue();
        build.Nested.Worker.Should().Be("uno/implementer");
        build.Nested.Stages.Select(s => s.Name).Should().StartWith(["make-change", "check-desktop-web"]);
        result.Model.Workers.Keys.Should().Contain("@uno/verifier").And.NotContain("@uno/foreman", "build-and-check has no foreman");
    }

    [Test]
    public void Overrides_change_the_borrowed_flow_and_are_marked()
    {
        var factory = Head + """
            blueprint:
              extends: uno/app-factory
              staffing:
                handoff: implementer
              params:
                triage:
                  tone: short
              gateOverrides:
                visual-review:
                  visual_signoff:
                    when: Only when a page's layout changed.
                handoff:
                  release_ok:
                    prompt: Is it ready?
                    outputs: yes or no
                nowhere:
                  gate: null
            """;
        var ws = WithUnoParts(Factory(factory, "source: matttanguayuno/factory-components\nbundles: [app-factory]\n"));
        var result = FactoryAnalyzer.Analyze(ws);
        var bp = result.Model.Blueprint!;

        bp.FindStage("handoff")!.Worker.Should().Be("implementer");
        bp.FindStage("handoff")!.Changes.Should().Contain(c => c.StartsWith("Done by implementer")).And.Contain("Gate 'release_ok' added in this factory");
        bp.FindStage("triage")!.Changes.Should().Equal("Fills in tone in this factory");
        bp.FindStage("visual-review")!.Gates.Single().When.Should().Be("Only when a page's layout changed.");
        bp.FindStage("visual-review")!.Gates.Single().Prompt.Should().StartWith("Compare the before and after", "the rest of the gate is kept");
        bp.FindStage("check-ios")!.Changes.Should().BeEmpty();

        result.Diagnostics.Should().ContainSingle(d => d.Code == "override-stage" && d.FilePath == "factory.yaml" && d.Message.Contains("'nowhere'"));
        result.Diagnostics.Should().Contain(d => d.Code == "worker-missing" && d.Message.Contains("'implementer'"), "implementer is not a worker of this factory");
    }

    [Test]
    public void Parts_the_import_does_not_select_are_errors()
    {
        var ws = WithUnoParts(Factory(Head + "blueprint:\n  extends: uno/app-factory\n",
            "source: matttanguayuno/factory-components\nbundles:\n  - weekly-uno-update\n  - nightly\n",
            ("workers/foreman/worker.md", "---\nextends: uno/foreman\n---\n")));
        var result = FactoryAnalyzer.Analyze(ws);

        result.Diagnostics.Should().Contain(d => d.Code == "import-bundle" && d.Message.Contains("'nightly'") && d.Message.Contains("app-factory, build-and-check, weekly-uno-update") && d.Line == 4);
        result.Diagnostics.Should().Contain(d => d.Code == "shared-unselected" && d.FilePath == "factory.yaml" && d.Message.Contains("uno/app-factory"));
        result.Diagnostics.Should().Contain(d => d.Code == "shared-unselected" && d.FilePath == "workers/foreman/worker.md");
        result.Model.Blueprint!.IsOpaque.Should().BeTrue();
    }

    [Test]
    public void A_second_foreman_from_a_bundle_is_reported()
    {
        // The bundle brings Uno's foreman, and nothing local extends it, so the factory has two (SPEC §5.2).
        var ws = WithUnoParts(Factory(Head + "blueprint:\n  worker: boss\n  start:\n    to: work\n  stages:\n    work:\n      worker: boss\n      prompt: Do it.\n      to: end\n",
            "source: matttanguayuno/factory-components\nbundles: [app-factory]\n",
            ("workers/boss/worker.md", "---\nworkerRole: foreman\n---\nRun it.\n")));
        var result = FactoryAnalyzer.Analyze(ws);
        result.Diagnostics.Should().Contain(d => d.Code == "foreman" && d.Severity == Severity.Error);

        // Leaving Uno's foreman out of the import fixes it.
        ws.Get("imports/uno.yaml")!.Text = "source: matttanguayuno/factory-components\nbundles: [app-factory]\nworkers:\n  include: [implementer]\n  exclude: [foreman]\n";
        WithUnoParts(ws);
        FactoryAnalyzer.Analyze(ws).Diagnostics.Should().NotContain(d => d.Code == "foreman" && d.Severity == Severity.Error);
    }

    [Test]
    public async Task Sources_are_read_from_GitHub_and_failures_are_explained()
    {
        var gh = new FakeGitHub { Owner = "matttanguayuno", Repo = "factory-components" };
        var files = Files("uno-parts");
        files["README.md"] = "# parts";
        files["examples/contoso-field/factory.yaml"] = "name: example";
        gh.Branches["main"] = files;
        var client = new GitHubClient(new HttpClient(gh), null, FakeGitHub.Api, FakeGitHub.Raw);

        var ws = Contoso();
        ws.Add("imports/other.yaml", "source: someone/missing\n");
        ws.Add("imports/lab.yaml", "source: gitlab.com:acme/parts\n");
        ws.Shared = await SharedParts.LoadAsync(ws, SharedParts.FromGitHub(client));

        ws.Shared.Signature.Should().Be(SharedParts.SignatureOf(ws));
        ws.Shared.Sources["uno"].Files.Keys.Should().Contain("blueprints/app-factory.yaml").And.NotContain(["README.md", "examples/contoso-field/factory.yaml"]);
        ws.Shared.Problems["other"].Should().NotBeEmpty();
        ws.Shared.Problems["lab"].Should().Contain("only read parts from GitHub");
        ws.Find("@uno/workers/foreman/worker.md")!.IsBorrowed.Should().BeTrue();

        var result = FactoryAnalyzer.Analyze(ws);
        result.Model.Shared.Keys.Should().Equal("uno");
        result.Model.Blueprint!.IsOpaque.Should().BeFalse("the source that loaded is still drawn");
        result.Diagnostics.Should().Contain(d => d.Code == "shared-load" && d.FilePath == "imports/other.yaml");

        // Editing an import makes the loaded parts stale until they are read again.
        ws.Get("imports/uno.yaml")!.Text += "path: parts\n";
        ws.Shared.Signature.Should().NotBe(SharedParts.SignatureOf(ws));
        FactoryAnalyzer.Analyze(ws).Diagnostics.Should().Contain(d => d.Code == "shared-pending" && d.FilePath == "imports/uno.yaml");
    }

    [Test]
    public async Task A_folder_and_a_pinned_commit_are_read_with_one_API_request()
    {
        var gh = new FakeGitHub { Owner = "acme", Repo = "mono" };
        gh.Branches["main"] = Files("uno-parts").ToDictionary(kv => "factory/parts/" + kv.Key, kv => kv.Value);
        var sha = gh.CommitOf("main");
        var client = new GitHubClient(new HttpClient(gh), null, FakeGitHub.Api, FakeGitHub.Raw);

        var source = await SharedSource.LoadAsync(client, "acme", "mono", sha, "factory/parts");

        source.Files.Keys.Should().Contain(["warp-factory-component-exports.yaml", "workers/foreman/worker.md"]);
        source.Title.Should().Be("Uno Platform factory components");
        source.WebUrl("runners/linux.yaml").Should().Be($"https://github.com/acme/mono/blob/{sha}/factory/parts/runners/linux.yaml");
        gh.Requests.Count(r => r.StartsWith(FakeGitHub.Api, StringComparison.Ordinal)).Should().Be(1, "a commit id needs no lookups");
    }

    [Test]
    public void Comparing_two_versions_that_borrow_the_same_parts_shows_only_what_changed()
    {
        var before = FactoryAnalyzer.Analyze(WithUnoParts(Contoso())).Model;
        var edited = Contoso();
        var yaml = edited.Get("factory.yaml")!.Text;
        edited.Get("factory.yaml")!.Text = yaml.Replace("    ios-verifier: ios-verifier\n", "");
        var after = FactoryAnalyzer.Analyze(WithUnoParts(edited)).Model;

        var c = Ofs.Core.Compare.FactoryComparison.Compare(before, after);
        c.Blueprint.Should().NotBeNull("both versions have their borrowed stages");
        var change = c.Scope(["blueprint", "stages", "change"]);
        change.Should().NotBeNull();
        change!.StageState("check-ios")!.Fields.Should().ContainSingle(f => f.Field == "Worker" && f.After == "uno/ios-verifier");
        c.Blueprint!.ChangeCount.Should().Be(1, "nothing else in the borrowed flow changed");
        c.Items.Should().Contain(i => i.Title.Contains("workers.ios-verifier"));
    }
}
