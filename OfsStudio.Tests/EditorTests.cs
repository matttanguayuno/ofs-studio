using Ofs.Core;
using Ofs.Core.Editing;
using Ofs.Core.Model;
using Ofs.Core.Samples;
using Ofs.Core.Yaml;

namespace OfsStudio.Tests;

public class EditorTests
{
    private const string Doc = """
        # header comment
        name: demo   # trailing
        prompt: |
          line one
          line two

        list:
          - a
          - b
        flow: [x, y]
        nested:
          inner: 1
          other: two
        """;

    private static string Acme => SampleCatalog.Load("acme-engineering").FactoryYaml!.Text;

    private static BlueprintModel Bp(string text) => BlueprintModel.Read(ParsedYaml.Parse(text, null))!;

    private static void AssertValid(string text)
    {
        var ws = SampleCatalog.Load("acme-engineering");
        ws.FactoryYaml!.Text = text;
        var result = FactoryAnalyzer.Analyze(ws);
        result.Diagnostics.Where(d => d.Severity == Severity.Error).Should().BeEmpty(text + "\n" + string.Join("\n", result.Diagnostics));
    }

    [Test]
    public void Problems_heading_reflects_the_diagnostic_count()
    {
        ProblemHeading.ForCount(0).Should().Be("Problems");
        ProblemHeading.ForCount(1).Should().Be("Problems (1)");
        ProblemHeading.ForCount(2).Should().Be("Problems (2)");
    }

    [Test]
    public void Set_scalar_keeps_comments()
    {
        var t = YamlEditor.SetScalar(Doc, ["name"], "renamed");
        t.Should().Contain("name: renamed   # trailing").And.Contain("# header comment");
        t = YamlEditor.SetScalar(Doc, ["nested", "inner"], "true");
        t.Should().Contain("inner: \"true\"");
        ParsedYaml.Parse(t, null).Root.Get("nested").Str("inner").Should().Be("true");
    }

    [Test]
    public void Replace_block_scalar_keeps_following_lines()
    {
        var t = YamlEditor.SetScalar(Doc, ["prompt"], "new one\nnew two\n");
        t.Should().Contain("prompt: |\n  new one\n  new two\n\nlist:");
        t = YamlEditor.SetScalar(Doc, ["prompt"], "single");
        t.Should().Contain("prompt: single\n\nlist:");
        ParsedYaml.Parse(t, null).Root.Str("prompt").Should().Be("single");
    }

    [Test]
    public void Plain_to_block_moves_trailing_comment()
    {
        var t = YamlEditor.SetScalar(Doc, ["name"], "a\nb\n");
        t.Should().Contain("name: | # trailing\n  a\n  b\n");
        ParsedYaml.Parse(t, null).Root.Str("name").Should().Be("a\nb\n");
    }

    [Test]
    public void Add_remove_rename_entries()
    {
        var t = YamlEditor.SetScalar(Doc, ["nested", "added"], "x: y");
        t.Should().Contain("  other: two\n  added: \"x: y\"");
        t = YamlEditor.SetScalar(Doc, ["nested", "first"], "1", insertBefore: ["inner"]);
        t.Should().Contain("nested:\n  first: \"1\"\n  inner: 1");
        t = YamlEditor.Remove(Doc, ["list"]);
        t.Should().NotContain("- a").And.Contain("flow: [x, y]");
        t = YamlEditor.RenameKey(Doc, ["nested", "inner"], "renamed");
        t.Should().Contain("  renamed: 1");
    }

    [Test]
    public void Sequences_block_and_flow()
    {
        var t = YamlEditor.AppendItem(Doc, ["list"], "c");
        t.Should().Contain("  - b\n  - c\nflow:");
        t = YamlEditor.AppendItem(Doc, ["flow"], "z");
        ParsedYaml.Parse(t, null).Root.StrList("flow").Should().Equal("x", "y", "z");
        t = YamlEditor.Remove(Doc, ["list", 0]);
        ParsedYaml.Parse(t, null).Root.StrList("list").Should().Equal("b");
    }

    [Test]
    public void Edit_stage_fields_in_sample()
    {
        var text = Acme;
        var triage = Bp(text).FindStage("triage")!;
        text = BlueprintEditor.SetStageField(text, triage, "displayName", "Triage the ask");
        text = BlueprintEditor.SetStageField(text, Bp(text).FindStage("triage")!, "prompt", "Line 1\r\nLine 2");
        var bp = Bp(text);
        bp.FindStage("triage")!.DisplayName.Should().Be("Triage the ask");
        bp.FindStage("triage")!.PromptText.Should().Be("Line 1\nLine 2\n");
        text.Should().Contain("    triage:\n      displayName: Triage the ask\n      worker: foreman");
        text.Should().Contain("# Inner loop: the implementer drives its own scope");
        AssertValid(text);
    }

    [Test]
    public void Edges_convert_between_simple_and_conditional()
    {
        var text = Acme;
        var bp = Bp(text);
        var hotfix = bp.FindStage("hotfix")!;
        text = BlueprintEditor.AddEdge(text, hotfix.Scope, hotfix, "spec", "The crash needs a design change.");
        bp = Bp(text);
        bp.FindStage("hotfix")!.Edges.Select(e => (e.Target, e.IsConditional)).Should().Equal(("handoff", true), ("spec", true));
        AssertValid(text);

        hotfix = bp.FindStage("hotfix")!;
        text = BlueprintEditor.MoveEdge(text, hotfix.Scope, hotfix, 1, -1);
        Bp(text).FindStage("hotfix")!.Edges.Select(e => e.Target).Should().Equal("spec", "handoff");

        hotfix = Bp(text).FindStage("hotfix")!;
        text = BlueprintEditor.RemoveEdge(text, hotfix.Scope, hotfix, 0);
        Bp(text).FindStage("hotfix")!.Edges.Select(e => e.Target).Should().Equal("handoff");
        AssertValid(text);

        var handoff = Bp(text).FindStage("handoff")!;
        text = BlueprintEditor.SetEdge(text, handoff.Scope, handoff, 0, "end", "Always.");
        Bp(text).FindStage("handoff")!.Edges.Should().ContainSingle(e => e.IsConditional && e.When == "Always.");
        AssertValid(text);
    }

    [Test]
    public void Add_rename_delete_stage()
    {
        var text = Acme;
        var bp = Bp(text);
        var name = BlueprintEditor.NewStageName(bp);
        text = BlueprintEditor.AddStage(text, bp.Root, name);
        Bp(text).Root.Stages.Last().Name.Should().Be("new-stage");
        AssertValid(text);

        text = BlueprintEditor.RenameStage(text, Bp(text).FindStage("spec")!, "design");
        bp = Bp(text);
        bp.FindStage("design").Should().NotBeNull();
        bp.FindStage("triage")!.Edges.Select(e => e.Target).Should().Contain("design");
        bp.FindStage("design")!.Edges.Select(e => e.Target).Should().Contain("design");
        AssertValid(text.Replace("- implement\n", "- implement\n")); // scorer still targets implement

        text = BlueprintEditor.DeleteStage(text, Bp(text).FindStage("design")!);
        bp = Bp(text);
        bp.FindStage("design").Should().BeNull();
        bp.FindStage("triage")!.Edges.Select(e => e.Target).Should().Equal("build", "handoff");
        AssertValid(text);
    }

    [Test]
    public void Insert_stage_between_two_stages()
    {
        // What the + under a stage does when the stage goes on to a single next step.
        var text = Acme;
        var handoff = Bp(text).FindStage("handoff")!;
        text = BlueprintEditor.AddStage(text, handoff.Scope, "notify", to: handoff.Edges[0].Target);
        text = BlueprintEditor.SetEdge(text, handoff.Scope, handoff, 0, "notify", null);
        var bp = Bp(text);
        bp.FindStage("handoff")!.Edges.Should().ContainSingle(e => e.Target == "notify" && !e.IsConditional);
        bp.FindStage("notify")!.Edges.Should().ContainSingle(e => e.Target == "end");
        AssertValid(text);
    }

    [Test]
    public void Nested_scope_stages_and_gates()
    {
        var text = Acme;
        var build = Bp(text).FindStage("build")!;
        text = BlueprintEditor.AddStage(text, build.Nested!, "verify", "reviewer", "Run the full verification suite.");
        var bp = Bp(text);
        bp.FindStage("verify")!.Scope.Owner!.Name.Should().Be("build");
        bp.FindStage("verify")!.Worker.Should().Be("reviewer");

        var review = bp.FindStage("review")!;
        text = BlueprintEditor.AddGate(text, review, "security_signoff");
        Bp(text).FindStage("review")!.Gates.Should().ContainSingle(g => g.Name == "security_signoff");
        text = BlueprintEditor.SetGateField(text, Bp(text).FindStage("review")!, "security_signoff", "when", "The diff touches auth code.");
        Bp(text).FindStage("review")!.Gates[0].When.Should().Be("The diff touches auth code.");

        var spec = Bp(text).FindStage("spec")!;
        text = BlueprintEditor.AddGate(text, spec, "second");
        Bp(text).FindStage("spec")!.Gates.Select(g => g.Name).Should().Equal("schema_signoff", "second");
        text = BlueprintEditor.RemoveGate(text, Bp(text).FindStage("review")!, "security_signoff");
        Bp(text).FindStage("review")!.Gates.Should().BeEmpty();
        AssertValid(text);
    }
}
