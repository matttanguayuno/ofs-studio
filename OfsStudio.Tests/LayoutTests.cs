using System.Globalization;
using System.Text;
using Ofs.Core;
using Ofs.Core.Graph;
using Ofs.Core.Samples;

namespace OfsStudio.Tests;

public class LayoutTests
{
    [Test]
    public void Acme_root_layout_is_layered_top_down()
    {
        var model = FactoryAnalyzer.Analyze(SampleCatalog.Load("acme-engineering")).Model;
        var layout = BlueprintLayout.Compute(model.Blueprint!.Root);

        var start = layout.Find(LayoutNode.StartId)!;
        var triage = layout.Find("triage")!;
        var end = layout.Find(LayoutNode.EndId)!;
        start.Rank.Should().Be(0);
        triage.Rank.Should().Be(1);
        end.Rank.Should().Be(layout.Nodes.Max(n => n.Rank));
        triage.Y.Should().BeGreaterThan(start.Bottom);

        // spec -> spec is a loop; everything else flows downward.
        layout.Edges.Should().ContainSingle(e => e.Style == EdgeStyle.Loop && e.From.Id == "spec" && e.To.Id == "spec");
        layout.Edges.Where(e => e.Style == EdgeStyle.Forward).Should().OnlyContain(e => e.To.Rank > e.From.Rank);

        // No two nodes overlap.
        foreach (var a in layout.Nodes)
        foreach (var b in layout.Nodes.Where(b => b != a))
        {
            var overlap = a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
            overlap.Should().BeFalse($"{a.Id} overlaps {b.Id}");
        }

        // Conditional edges get labels.
        layout.Edges.Where(e => e.Order > 0).Should().OnlyContain(e => e.LabelAt != null);
        WriteSvg(layout, "acme-root.svg");
        WriteSvg(BlueprintLayout.Compute(model.Blueprint.Root.Find("build")!.Nested!), "acme-build.svg");
    }

    [Test]
    public void Automations_sit_above_what_they_start()
    {
        var model = FactoryAnalyzer.Analyze(SampleCatalog.Load("acme-engineering")).Model;
        var root = model.Blueprint!.Root;
        var plain = BlueprintLayout.Compute(root);
        var layout = BlueprintLayout.Compute(root, entries:
        [
            new LayoutEntry("(automation)slack-intake", null),
            new LayoutEntry("(automation)ready-issue", null),
            new LayoutEntry("(automation)sentry-crash", "hotfix"),
            new LayoutEntry("(automation)ghost", "no-such-stage"),
        ]);

        var start = layout.Find(LayoutNode.StartId)!;
        var hotfix = layout.Find("hotfix")!;
        var slack = layout.Find("(automation)slack-intake")!;
        var ready = layout.Find("(automation)ready-issue")!;
        var sentry = layout.Find("(automation)sentry-crash")!;
        layout.Find("(automation)ghost").Should().BeNull("an automation that points at a missing stage is not drawn");

        // The two that start at Start get a row of their own above it, side by side and centered on it.
        slack.Rank.Should().Be(0);
        ready.Rank.Should().Be(0);
        start.Rank.Should().Be(1);
        slack.Bottom.Should().BeLessThan(start.Y);
        ((slack.X + ready.X + ready.Width) / 2).Should().BeApproximately(start.CenterX, 1);

        // The Sentry alert sits in the row above the hotfix stage.
        sentry.Rank.Should().Be(hotfix.Rank - 1);
        sentry.Bottom.Should().BeLessThan(hotfix.Y);

        // Each draws one entry path into its target, and the stages keep their order from top to bottom.
        layout.Edges.Where(e => e.Style == EdgeStyle.Entry).Select(e => (e.From.Id, e.To.Id)).Should().BeEquivalentTo(new[]
        {
            ("(automation)slack-intake", LayoutNode.StartId),
            ("(automation)ready-issue", LayoutNode.StartId),
            ("(automation)sentry-crash", "hotfix"),
        });
        layout.Edges.Where(e => e.Style == EdgeStyle.Entry).Should().OnlyContain(e => e.Edge == null && e.Order == 0);
        foreach (var n in plain.Nodes) layout.Find(n.Id)!.Rank.Should().Be(n.Rank + 1, n.Id);

        foreach (var a in layout.Nodes)
        foreach (var b in layout.Nodes.Where(b => b != a))
        {
            var overlap = a.X < b.X + b.Width && b.X < a.X + a.Width && a.Y < b.Y + b.Height && b.Y < a.Y + a.Height;
            overlap.Should().BeFalse($"{a.Id} overlaps {b.Id}");
        }

        WriteSvg(layout, "acme-root-automations.svg");
    }

    [Test]
    public void Layout_handles_broken_graphs()
    {
        var model = FactoryAnalyzer.Analyze(SampleCatalog.Load("needs-fixes")).Model;
        var layout = BlueprintLayout.Compute(model.Blueprint!.Root);
        layout.Nodes.Should().HaveCount(model.Blueprint.Root.Stages.Count + 2);
        WriteSvg(layout, "needs-fixes.svg");
    }

    /// <summary>Debug output: a quick SVG of the layout, written next to the test binaries.</summary>
    private static void WriteSvg(GraphLayout layout, string name)
    {
        string F(double d) => d.ToString("0.#", CultureInfo.InvariantCulture);
        var sb = new StringBuilder();
        sb.Append($"<svg xmlns='http://www.w3.org/2000/svg' width='{F(layout.Width)}' height='{F(layout.Height)}' font-family='sans-serif' font-size='12'>");
        sb.Append("<rect width='100%' height='100%' fill='#f6f5f8'/>");
        foreach (var e in layout.Edges)
        {
            var d = new StringBuilder($"M{F(e.Start.X)},{F(e.Start.Y)}");
            foreach (var s in e.Segments)
                d.Append(s.Control is { } c ? $" Q{F(c.X)},{F(c.Y)} {F(s.To.X)},{F(s.To.Y)}" : $" L{F(s.To.X)},{F(s.To.Y)}");
            var color = e.Style == EdgeStyle.Loop ? "#c0620a" : e.Style == EdgeStyle.Entry ? "#5b5bd6" : "#888";
            sb.Append($"<path d='{d}' fill='none' stroke='{color}' stroke-width='1.5' {(e.Style == EdgeStyle.Loop ? "stroke-dasharray='5 4'" : "")}/>");
            var end = e.Route[^1];
            sb.Append($"<circle cx='{F(end.X)}' cy='{F(end.Y)}' r='3' fill='{color}'/>");
            if (e.LabelAt is { } l)
            {
                sb.Append($"<rect x='{F(l.X - 80)}' y='{F(l.Y - 11)}' width='160' height='22' rx='11' fill='white' stroke='#ccc'/>");
                var text = (e.When ?? "").Length > 24 ? e.When![..24] + "…" : e.When;
                sb.Append($"<text x='{F(l.X)}' y='{F(l.Y + 4)}' text-anchor='middle'>{e.Order}. {System.Security.SecurityElement.Escape(text)}</text>");
            }
        }

        foreach (var n in layout.Nodes)
        {
            sb.Append($"<rect x='{F(n.X)}' y='{F(n.Y)}' width='{F(n.Width)}' height='{F(n.Height)}' rx='10' fill='white' stroke='#999'/>");
            sb.Append($"<text x='{F(n.X + 12)}' y='{F(n.Y + 22)}' font-weight='bold'>{System.Security.SecurityElement.Escape(n.Stage?.Title ?? n.Id)}</text>");
        }

        sb.Append("</svg>");
        var dir = Path.Combine(TestContext.CurrentContext.WorkDirectory, "layout");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name), sb.ToString());
    }
}
