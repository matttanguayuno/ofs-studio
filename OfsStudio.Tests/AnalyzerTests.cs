using Ofs.Core;
using Ofs.Core.Samples;
using Ofs.Core.Workspace;

namespace OfsStudio.Tests;

public class AnalyzerTests
{
    private static AnalysisResult Analyze(string sample) => FactoryAnalyzer.Analyze(SampleCatalog.Load(sample));

    [Test]
    public void Repositories_link_to_their_code_forge()
    {
        var m = Analyze("uno-app").Model;
        m.Repositories.Select(r => r.WebUrl(m.CodeForges)).Should().Equal("https://github.com/contoso/field-app");

        // With several forges and none named on the repository, the page is unknown.
        new Ofs.Core.Model.RepositoryRef("acme", "app", null, false, 1).WebUrl(["github", "gitlab"]).Should().BeNull();
        new Ofs.Core.Model.RepositoryRef("group/sub", "app", "gitlab", false, 1).WebUrl(["github", "gitlab"]).Should().Be("https://gitlab.com/group/sub/app");
        new Ofs.Core.Model.RepositoryRef("acme", "app", "azure-devops", false, 1).WebUrl(["azure-devops"]).Should().BeNull();
    }

    [TestCase("acme-engineering")]
    [TestCase("quickstart")]
    [TestCase("uno-app")]
    public void Valid_samples_have_no_errors_or_warnings(string sample)
    {
        var result = Analyze(sample);
        result.Diagnostics.Where(d => d.Severity != Severity.Info).Should().BeEmpty(
            string.Join("\n", result.Diagnostics));
    }

    [Test]
    public void Acme_model_is_cross_linked()
    {
        var m = Analyze("acme-engineering").Model;
        m.Name.Should().Be("acme-engineering");
        m.Workers.Keys.Should().BeEquivalentTo("foreman", "spec-writer", "implementer", "reviewer");
        m.Foreman!.Name.Should().Be("foreman");
        m.Workers["spec-writer"].Skills.Should().ContainSingle(s => s.Name == "spec-format");
        m.Skills.Should().ContainSingle(s => s.Name == "crash-investigation");
        m.Benchmarks.Single().Tasks.Should().ContainSingle();
        m.Runners.Should().HaveCount(3);
        m.Automations.Should().HaveCount(4);

        var bp = m.Blueprint!;
        bp.Root.Stages.Select(s => s.Name).Should().Equal("triage", "spec", "build", "hotfix", "handoff");
        var build = bp.Root.Find("build")!;
        build.Kind.Should().Be(Ofs.Core.Model.StageKind.Scope);
        build.Nested!.Stages.Select(s => s.Name).Should().Equal("implement", "review");
        build.Nested.Find("implement")!.RunsInline.Should().BeTrue();
        build.Nested.Find("review")!.RunsInline.Should().BeFalse();
        bp.Root.Find("spec")!.Gates.Should().ContainSingle(g => g.Name == "schema_signoff");
        bp.Root.Find("triage")!.Edges.Should().HaveCount(3);
    }

    [Test]
    public void Disconnected_stage_entered_by_automation_is_info()
    {
        var result = Analyze("acme-engineering");
        result.Diagnostics.Should().ContainSingle(d => d.Code == "stage-disconnected")
            .Which.Message.Should().Contain("entered directly");
    }

    [Test]
    public void Needs_fixes_reports_expected_problems()
    {
        var result = Analyze("needs-fixes");
        var text = string.Join("\n", result.Diagnostics);
        TestContext.Out.WriteLine(text);

        string[] expectedCodes =
        [
            "foreman", "runner-missing", "repo-forge", "repo-missing", "spawnable-blueprint", "worker-missing",
            "blueprint-root", "edge-target", "end-unreachable", "stage-reserved", "automation-stage", "automation-override",
            "schedule-cron", "scorer-labels", "scorer-rubric", "schema",
        ];
        foreach (var code in expectedCodes)
        {
            result.Diagnostics.Should().Contain(d => d.Code == code, $"expected a '{code}' diagnostic in:\n{text}");
        }

        // Schema errors are mapped back to YAML lines and phrased for humans.
        result.Diagnostics.Should().Contain(d => d.Code == "schema" && d.FilePath == "factory.yaml" && d.Message.Contains("Unknown property 'owner'") && d.Line == 5);
        result.Diagnostics.Should().Contain(d => d.Code == "schema" && d.FilePath == "workers/builder/worker.md" && d.Message.Contains("workerRole") && d.Line == 3);
        result.Diagnostics.Should().Contain(d => d.Code == "schema" && d.Message.Contains("mutually exclusive"));
        result.Diagnostics.Should().Contain(d => d.FilePath == "runners/linux-default.yaml" && d.Message.Contains("'linux'"));
        result.Diagnostics.Should().Contain(d => d.FilePath == "automations/nightly/automation.md" && d.Message.Contains("Must not declare any of"));
    }

    [Test]
    public void Yaml_errors_are_located()
    {
        var ws = SampleCatalog.CreateNew("x");
        ws.Get("factory.yaml")!.Text += "name: duplicate\n";
        var result = FactoryAnalyzer.Analyze(ws);
        result.Diagnostics.Should().Contain(d => d.Code == "yaml-syntax" && d.Line > 20 && d.Message.Contains("Duplicate key"));
    }

    [Test]
    public void New_factory_is_valid()
    {
        var result = FactoryAnalyzer.Analyze(SampleCatalog.CreateNew("my-factory"));
        result.Diagnostics.Should().BeEmpty(string.Join("\n", result.Diagnostics));
    }

    [Test]
    public void Warp_runtime_version_skips_schema_validation()
    {
        var ws = new FactoryWorkspace("warp");
        ws.Add("factory.yaml", "schemaVersion: v1alpha1\nname: x\nalias: Webapp\nrepositories: []\nworkerDefaults:\n  model: auto\n");
        ws.Add("workers/foreman/worker.md", "---\nworkerRole: FOREMAN\n---\nHi\n");
        var result = FactoryAnalyzer.Analyze(ws);
        result.Diagnostics.Should().Contain(d => d.Code == "schema-version" && d.Severity == Severity.Warning);
        result.Diagnostics.Should().NotContain(d => d.Code == "schema");
    }

    [TestCase("workers/a/worker.md", FileKind.Worker, "a")]
    [TestCase("workers/@shared/task-worker/worker.md", FileKind.Worker, "@shared/task-worker")]
    [TestCase("workers/a/skills/x/SKILL.md", FileKind.WorkerSkill, "x")]
    [TestCase("runners/@shared/linux.yaml", FileKind.Runner, "@shared/linux")]
    [TestCase("benchmarks/s/tasks/t.yaml", FileKind.BenchmarkTask, "t")]
    [TestCase("imports/platform.yml", FileKind.Import, "platform")]
    [TestCase("skills/a/b/SKILL.md", FileKind.Skill, "b")]
    [TestCase("docs/x.md", FileKind.Other, null)]
    public void Paths_are_classified(string path, FileKind kind, string? name)
    {
        var c = FactoryLayout.Classify(path);
        c.Kind.Should().Be(kind);
        c.Name.Should().Be(name);
    }
}

public class EffectiveSettingsTests
{
    [Test]
    public void Worker_inherits_and_overrides()
    {
        var m = FactoryAnalyzer.Analyze(SampleCatalog.Load("acme-engineering")).Model;
        var impl = Ofs.Core.Model.EffectiveSettings.ForWorker(m, m.Workers["implementer"]).ToDictionary(r => r.Setting);
        impl["model / harness"].Value.Should().Be("model claude-sonnet-4-6");
        impl["model / harness"].Source.Should().Be("workerDefaults");
        impl["runner"].Value.Should().Be("linux-large");
        impl["runner"].IsOverride.Should().BeTrue();
        impl["secrets"].Value.Should().Be("NPM_READ_TOKEN, SENTRY_AUTH_TOKEN");

        var spec = Ofs.Core.Model.EffectiveSettings.ForWorker(m, m.Workers["spec-writer"]).ToDictionary(r => r.Setting);
        spec["model / harness"].Value.Should().Be("harness claude-code · claude-opus-4-6 · reasoning high");

        var deps = Ofs.Core.Model.EffectiveSettings.ForAutomation(m, m.Automations.Single(a => a.Name == "weekly-deps")).ToDictionary(r => r.Setting);
        deps["model / harness"].Value.Should().Be("model claude-haiku-4-5");
        deps["runner"].Value.Should().Be("linux-large");
        deps["requiredRepos"].Value.Should().Contain("acme-eng/storefront");
    }
}
