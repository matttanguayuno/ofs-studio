using Ofs.Core;
using Ofs.Core.Graph;
using Ofs.Core.Samples;

namespace OfsStudio.Tests;

public class FactoryMapTests
{
    private static FactoryMap Map(string sample) => FactoryMap.Build(FactoryAnalyzer.Analyze(SampleCatalog.Load(sample)).Model);

    [Test]
    public void Acme_automations_reach_the_worker_that_does_their_stage()
    {
        var map = Map("acme-engineering");
        map.EntryWorker.Should().Be("foreman");
        map.Automations.Select(a => (a.Model.Name, a.Worker)).Should().BeEquivalentTo(new[]
        {
            ("ready-issue", "foreman"),
            ("slack-intake", "foreman"),
            ("sentry-crash", "implementer"), // stage hotfix is the implementer's
            ("weekly-deps", "implementer"),
        });
        map.Automations.Single(a => a.Model.Name == "sentry-crash").Stage.Should().Be("hotfix");
        map.Automations.Should().OnlyContain(a => !a.IsStageMissing);
    }

    [Test]
    public void Uno_app_checks_each_platform_on_its_own_runner()
    {
        var map = Map("uno-app");
        map.Runners.Select(r => (r.Name, string.Join(",", r.Workers))).Should().Equal(
            ("uno-linux", "foreman,implementer,verifier"),
            ("uno-macos", "ios-verifier"),
            ("uno-windows", "windows-verifier"));
        map.FindWorker("ios-verifier")!.Stages.Select(s => s.Name).Should().Equal("check-ios");
        map.Automations.Single(a => a.Model.Name == "uno-update").Worker.Should().Be("implementer"); // the change scope is the implementer's
        map.Checks.Single().Workers.Should().Equal("implementer");
    }

    [Test]
    public void Acme_workers_come_foreman_first_and_run_on_their_runner_or_the_default()
    {
        var map = Map("acme-engineering");
        map.Workers[0].Name.Should().Be("foreman");
        map.Workers.Select(w => w.Name).Should().BeEquivalentTo("foreman", "spec-writer", "implementer", "reviewer");
        map.Workers.Should().OnlyContain(w => w.Kind == MapPartKind.Local);

        var implementer = map.FindWorker("implementer")!;
        implementer.Runner.Should().Be("linux-large");
        implementer.RunnerFromDefaults.Should().BeFalse();
        implementer.Stages.Select(s => s.Name).Should().BeEquivalentTo("build", "implement", "hotfix");

        var foreman = map.FindWorker("foreman")!;
        foreman.Runner.Should().Be("linux-standard");
        foreman.RunnerFromDefaults.Should().BeTrue();
    }

    [Test]
    public void Acme_runners_list_their_workers_and_unused_ones_come_last()
    {
        var map = Map("acme-engineering");
        map.Runners.Select(r => r.Name).Should().Equal("linux-standard", "linux-large", "macos-xcode");
        map.FindRunner("linux-standard")!.Workers.Should().BeEquivalentTo("foreman", "spec-writer", "reviewer");
        map.FindRunner("linux-standard")!.IsDefault.Should().BeTrue();
        map.FindRunner("linux-large")!.Workers.Should().Equal("implementer");
        map.FindRunner("macos-xcode")!.Workers.Should().BeEmpty();
    }

    [Test]
    public void Acme_checks_point_at_the_worker_of_their_stage()
    {
        var map = Map("acme-engineering");
        var quality = map.Checks.Single(c => c.Model.Path.Contains("implementation-quality"));
        quality.Workers.Should().Equal("implementer");
        quality.Stages.Should().Equal("implement");
        quality.IsBenchmark.Should().BeFalse();

        var efficiency = map.Checks.Single(c => c.Model.Path.Contains("task-efficiency"));
        efficiency.IsWholeTask.Should().BeTrue();
        efficiency.Workers.Should().BeEmpty();

        var bench = map.Checks.Single(c => c.IsBenchmark);
        bench.Workers.Should().Equal("implementer");
        map.ChecksFor("implementer").Should().HaveCount(2);
    }

    [Test]
    public void Quickstart_without_a_blueprint_hands_automations_to_the_foreman()
    {
        var map = Map("quickstart");
        map.Automations.Should().ContainSingle().Which.Worker.Should().Be("foreman");
        map.Workers.Select(w => w.Name).Should().Equal("foreman", "implementer");
        map.Runners.Should().ContainSingle().Which.Workers.Should().BeEquivalentTo("foreman", "implementer");
    }

    [Test]
    public void Needs_fixes_shows_what_is_missing()
    {
        var map = Map("needs-fixes");

        // The nightly automation names a stage the blueprint does not have.
        var nightly = map.Automations.Single();
        nightly.IsStageMissing.Should().BeTrue();
        nightly.Worker.Should().BeNull();

        // The builder names a runner nobody defined.
        var missing = map.FindRunner("linux-xl")!;
        missing.Kind.Should().Be(MapPartKind.Missing);
        missing.Workers.Should().Equal("builder");
    }

    [Test]
    public void Workers_without_any_runner_share_the_runtime_default()
    {
        var ws = new Ofs.Core.Workspace.FactoryWorkspace("t");
        ws.Add("factory.yaml", "schemaVersion: \"0.2.0\"\nname: t\n");
        ws.Add("workers/foreman/worker.md", "---\nworkerRole: foreman\n---\nRoute work.\n");
        ws.Add("workers/coder/worker.md", "---\nextends: shared/coder\n---\n");
        var map = FactoryMap.Build(FactoryAnalyzer.Analyze(ws).Model);
        map.Runners.Should().ContainSingle().Which.Kind.Should().Be(MapPartKind.RuntimeDefault);
        map.FindRunner(null)!.Workers.Should().Equal("foreman", "coder");
    }
}
