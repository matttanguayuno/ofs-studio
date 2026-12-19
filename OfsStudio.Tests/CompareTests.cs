using Ofs.Core;
using Ofs.Core.Compare;
using Ofs.Core.Samples;
using Ofs.Core.Workspace;

namespace OfsStudio.Tests;

public class CompareTests
{
    private static FactoryComparison Compare(FactoryWorkspace before, FactoryWorkspace after) =>
        FactoryComparison.Compare(FactoryAnalyzer.Analyze(before).Model, FactoryAnalyzer.Analyze(after).Model);

    private static FactoryWorkspace Acme() => SampleCatalog.Load("acme-engineering");

    [Test]
    public void Same_factory_has_no_changes()
    {
        var c = Compare(Acme(), Acme());
        c.IsEmpty.Should().BeTrue();
        c.Items.Should().BeEmpty();
        c.Blueprint!.ChangeCount.Should().Be(0);
    }

    [Test]
    public void Finds_blueprint_changes()
    {
        var after = Acme();
        var y = after.FactoryYaml!;
        y.Text = y.Text
            .Replace("displayName: Crash hotfix", "displayName: Hotfix")
            .Replace("        - stage: handoff\n          when: Simple question or unclear ask; respond directly.\n", "")
            .Replace("when: A spec is needed, or the change spans multiple services or schemas.", "when: A spec is needed.")
            .Replace("          worker: reviewer\n", "          worker: implementer\n")
            .Replace("    handoff:\n", "    notify:\n      worker: foreman\n      prompt: Tell the requester.\n      to: end\n\n    handoff:\n");

        var c = Compare(Acme(), after);
        var root = c.Blueprint!;
        root.StageState("hotfix")!.Fields.Should().ContainSingle(f => f.Field == "Name" && f.After == "Hotfix");
        root.StageState("notify")!.Kind.Should().Be(ChangeKind.Added);
        root.EdgeState("triage", "handoff")!.Kind.Should().Be(ChangeKind.Removed);
        root.EdgeState("triage", "spec")!.Kind.Should().Be(ChangeKind.Changed);
        root.EdgeState("triage", "spec")!.WhenAfter.Should().Be("A spec is needed.");
        root.StageState("build")!.InsideCount.Should().Be(1);
        root.Children.Single().StageState("review")!.Fields.Should().ContainSingle(f => f.Field == "Worker" && f.After == "implementer");

        // The removed transition is kept in the merged diagram so it can be drawn.
        root.Merged.Find("triage")!.Edges.Select(e => e.Target).Should().Contain("handoff");
        root.Merged.Stages.Select(s => s.Name).Should().Equal("triage", "spec", "build", "hotfix", "notify", "handoff");

        c.Items.Should().Contain(i => i.Title == "Changed stage Crash hotfix" || i.Title == "Changed stage Hotfix");
        c.Items.Should().Contain(i => i.Title == "Added stage Notify");
        c.Items.Should().Contain(i => i.Title.StartsWith("Removed path Triage → Handoff"));
        c.Items.Should().Contain(i => i.Title.StartsWith("Changed condition Triage → Write spec"));
        c.Items.Should().Contain(i => i.Title == "Changed stage Build & review › Review" && i.ScopePath!.Length > 1);
        c.Items.Where(i => i.Group == "Blueprint").Should().OnlyContain(i => i.FilePath == "factory.yaml");
    }

    [Test]
    public void Removed_stage_is_put_back_where_it_was()
    {
        var after = Acme();
        var y = after.FactoryYaml!;
        var start = y.Text.IndexOf("    hotfix:\n", StringComparison.Ordinal);
        var end = y.Text.IndexOf("    handoff:\n", StringComparison.Ordinal);
        y.Text = y.Text.Remove(start, end - start);

        var c = Compare(Acme(), after);
        c.Blueprint!.StageState("hotfix")!.Kind.Should().Be(ChangeKind.Removed);
        c.Blueprint.Merged.Stages.Select(s => s.Name).Should().Equal("triage", "spec", "build", "hotfix", "handoff");
        c.Blueprint.EdgeState("hotfix", "handoff")!.Kind.Should().Be(ChangeKind.Removed);
        c.Items.Should().ContainSingle(i => i.Group == "Blueprint").Which.Title.Should().Be("Removed stage Crash hotfix");
    }

    [Test]
    public void Finds_resource_settings_and_file_changes()
    {
        var after = Acme();
        var impl = after.Get("workers/implementer/worker.md")!;
        impl.Text = impl.Text.Replace("runner: linux-large", "runner: linux-standard") + "\nAlways run the linter.\n";
        after.Add("automations/nightly/automation.md", "---\ndescription: Nightly cleanup.\nworker: foreman\ntriggers:\n  - provider: schedule\n    cron: \"0 3 * * *\"\n---\nClean up.\n");
        after.Remove("runners/macos-xcode.yaml");
        var y = after.FactoryYaml!;
        y.Text = y.Text.Replace("model: claude-sonnet-4-6", "model: claude-opus-4-6");
        after.Get("README.md")!.Text += "\nMore notes.\n";

        var c = Compare(Acme(), after);
        c.Items.Should().ContainSingle(i => i.Title == "Changed worker implementer")
            .Which.Detail.Should().Contain("runner: linux-large → linux-standard").And.Contain("instructions changed");
        c.Items.Should().Contain(i => i.Title == "Added automation nightly" && i.Kind == ChangeKind.Added);
        c.Items.Should().Contain(i => i.Title == "Removed runner macos-xcode");
        c.Items.Should().Contain(i => i.Group == "Settings" && i.Title == "workerDefaults.model" && i.Detail == "claude-sonnet-4-6 → claude-opus-4-6");
        c.Items.Should().Contain(i => i.Group == "Other files" && i.FilePath == "README.md");
        c.Files.Select(f => (f.Path, f.Kind)).Should().Contain([
            ("automations/nightly/automation.md", ChangeKind.Added),
            ("runners/macos-xcode.yaml", ChangeKind.Removed),
            ("workers/implementer/worker.md", ChangeKind.Changed)]);
        c.Items.Select(i => i.Group).Distinct().Should().Equal("Workers", "Automations", "Runners", "Settings", "Other files");
    }

    [Test]
    public void Two_paths_to_the_same_stage_are_paired_in_order()
    {
        var before = Acme();
        var y = before.FactoryYaml!;
        y.Text = y.Text.Replace("      prompt: Respond with the result and link any pull requests or artifacts.\n      to: end",
            "      prompt: Respond with the result and link any pull requests or artifacts.\n      to:\n        - stage: end\n          when: Done.\n        - stage: end\n          when: Cancelled.");
        var after = Acme();
        after.FactoryYaml!.Text = y.Text.Replace("when: Cancelled.", "when: Cancelled by a person.");

        var c = Compare(before, after);
        c.Blueprint!.Edges.Should().ContainSingle().Which.Should().Match<EdgeChange>(e =>
            e.Kind == ChangeKind.Changed && e.WhenBefore == "Cancelled." && e.WhenAfter == "Cancelled by a person.");
    }

    [Test]
    public void Added_blueprint_shows_every_stage_as_new()
    {
        var c = Compare(SampleCatalog.Load("quickstart"), Acme());
        c.Blueprint!.Merged.Stages.Should().HaveCount(5);
        c.Blueprint.Stages.Values.Should().OnlyContain(s => s.Kind == ChangeKind.Added);
        c.Items.Should().Contain(i => i.Title == "Added a blueprint");
        c.Items.Should().NotContain(i => i.Title.StartsWith("New path"), "the paths come with the new blueprint");
        c.Blueprint!.Edges.Should().OnlyContain(e => c.Blueprint.IsImplied(e));
    }

    [Test]
    public void Text_diff_shows_changed_lines_with_context()
    {
        var before = string.Join("\n", Enumerable.Range(1, 20).Select(i => $"line {i}"));
        var after = before.Replace("line 10", "line ten") + "\nline 21";
        var lines = TextDiff.Lines(before, after);
        lines.Where(l => l.Kind == DiffLineKind.Removed).Should().ContainSingle(l => l.Text == "line 10" && l.OldLine == 10);
        lines.Where(l => l.Kind == DiffLineKind.Added).Select(l => l.Text).Should().Equal("line ten", "line 21");
        lines.First().Kind.Should().Be(DiffLineKind.Skipped);
        lines.Count(l => l.Kind == DiffLineKind.Same).Should().Be(9);
        TextDiff.Lines(null, "a\nb").Should().OnlyContain(l => l.Kind == DiffLineKind.Added);
    }

    [Test]
    public void A_factory_that_did_not_exist_before_is_all_new()
    {
        var c = Compare(new FactoryWorkspace("nothing"), Acme());
        c.Files.Should().OnlyContain(f => f.Kind == ChangeKind.Added);
        c.Blueprint!.Stages.Values.Should().OnlyContain(s => s.Kind == ChangeKind.Added);
        c.Items.Should().Contain(i => i.Title == "Added a blueprint");
        c.Items.Should().NotContain(i => i.Title.StartsWith("New path"), "the paths come with the new blueprint");
        c.Items.Should().NotContain(i => i.Detail == "nothing");
        c.Blueprint!.Edges.Should().OnlyContain(e => c.Blueprint.IsImplied(e));
    }

    [Test]
    public void Long_texts_show_only_the_words_that_changed()
    {
        var (before, after) = TextDiff.Excerpt(
            "Structured inventory with file paths, key exchange, signing/certificates, and symmetric/hash usage, plus open questions.",
            "Structured inventory with file paths, key exchange, signing and certificates, and symmetric ciphers and hashing, plus open questions.");
        before.Should().Be("… file paths, key exchange, signing/certificates, and symmetric/hash usage, plus open questions.");
        after.Should().Be("… file paths, key exchange, signing and certificates, and symmetric ciphers and hashing, plus open questions.");
        TextDiff.Excerpt("one two", "three four").Should().Be(("one two", "three four"));
    }

    [Test]
    public void Stages_show_changes_to_what_they_use()
    {
        var after = Acme();
        var impl = after.Get("workers/implementer/worker.md")!;
        impl.Text += "\nAlways run the linter.\n";
        after.Get("stages/spec.md")!.Text += "\nKeep it short.\n";
        var skill = after.Files.First(f => f.Path.StartsWith("workers/spec-writer/skills/spec-format/", StringComparison.Ordinal));
        skill.Text += "\nOne more rule.\n";
        var runner = after.Get("runners/linux-standard.yaml") ?? after.Files.First(f => f.Path.StartsWith("runners/linux-standard", StringComparison.Ordinal));
        runner.Text += "\n# bigger disk\n";
        var sentry = after.Get("automations/sentry-crash/automation.md")!;
        sentry.Text += "\nPage the on-call engineer too.\n";

        var c = Compare(Acme(), after);
        var root = c.Blueprint!;

        // Nothing in factory.yaml changed, yet the blueprint shows where each change lands.
        root.ChangeCount.Should().Be(0);
        root.Related("hotfix").Select(r => r.Kind).Should().Equal(["Worker"], "the automation that starts hotfix is marked on its own tag");
        root.Related("hotfix").Should().Contain(r => r.Text == "Worker implementer changed" && r.FilePath == "workers/implementer/worker.md");
        root.Related("spec").Select(r => r.Kind).Should().Contain(["Prompt", "Skill"]);
        root.Related("spec").Should().Contain(r => r.Text == "Skill spec-format of spec-writer changed");
        root.Related("build").Should().Contain(r => r.Kind == "Worker", "the implementer leads that sub-workflow");
        root.Children.Single().Related("implement").Should().Contain(r => r.Kind == "Worker");

        // The foreman runs on the default runner, which changed; so does triage, which the foreman does.
        root.Related(FactoryComparison.StartKey).Should().Contain(r => r.Kind == "Runner");
        root.Related("triage").Should().Contain(r => r.Kind == "Runner");
        root.Related("handoff").Should().NotContain(r => r.Kind == "Worker");
    }

    [Test]
    public void Shared_skills_are_listed_once_rather_than_on_every_stage()
    {
        var after = Acme();
        after.Add("skills/style-guide/SKILL.md", "---\nname: style-guide\ndescription: How we write.\n---\nWrite plainly.\n");

        var c = Compare(Acme(), after);
        c.SharedSkills.Should().ContainSingle(r => r.Text == "Shared skill style-guide is new");
        c.Blueprint!.WithRelated.Should().BeEmpty();
    }
}
