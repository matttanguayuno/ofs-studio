using Ofs.Core.Samples;
using Ofs.Core.Workspace;

namespace OfsStudio.Tests;

public class TextSearchTests
{
    private static FactoryWorkspace Acme => SampleCatalog.Load("acme-engineering");

    [Test]
    public void Finds_reviewer_in_acme_ignoring_case_with_line_numbers()
    {
        foreach (var query in new[] { "reviewer", "REVIEWER", "  Reviewer " })
        {
            var result = TextSearch.Find(Acme.Files, query);
            result.Summary.Should().Be("4 lines in 3 files", query);
            result.IsTruncated.Should().BeFalse();
            result.Matches.Select(m => (m.File.Path, m.Line)).Should().Equal(
                ("factory.yaml", 78),
                ("factory.yaml", 93),
                ("stages/spec.md", 8),
                ("workers/reviewer/worker.md", 8));
        }
    }

    [Test]
    public void Lines_are_one_based_and_trimmed()
    {
        var file = new FactoryFile("notes.md", "first\n   needle here   \nthird\n\tNEEDLE\n");
        var result = TextSearch.Find([file], "needle");
        result.Matches.Select(m => (m.Line, m.Text)).Should().Equal((2, "needle here"), (4, "NEEDLE"));

        TextSearch.Find(Acme.Files, "reviewer").Matches.Single(m => m.Line == 93).Text.Should().Be("worker: reviewer");
    }

    [Test]
    public void Summary_uses_singular_for_one()
    {
        TextSearch.Summary(1, 1).Should().Be("1 line in 1 file");
        TextSearch.Summary(2, 1).Should().Be("2 lines in 1 file");
        TextSearch.Summary(4, 3).Should().Be("4 lines in 3 files");
        TextSearch.Find([new FactoryFile("a.md", "one match\nnothing")], "match").Summary.Should().Be("1 line in 1 file");
    }

    [Test]
    public void Lists_at_most_100_lines_and_counts_them_all()
    {
        var files = new[]
        {
            new FactoryFile("a.md", string.Join("\n", Enumerable.Range(1, 80).Select(i => $"hit {i}"))),
            new FactoryFile("b.md", string.Join("\n", Enumerable.Range(1, 70).Select(i => $"hit {i}"))),
        };

        var result = TextSearch.Find(files, "hit");
        result.Matches.Should().HaveCount(TextSearch.MaxLines).And.HaveCount(100);
        result.LineCount.Should().Be(150);
        result.FileCount.Should().Be(2);
        result.IsTruncated.Should().BeTrue();
        result.Matches.Last().Should().Match<TextMatch>(m => m.File.Path == "b.md" && m.Line == 20);

        TextSearch.Find(files.Take(1), "hit").IsTruncated.Should().BeFalse();
    }

    [Test]
    public void Finds_unsaved_edits()
    {
        var ws = Acme;
        var spec = ws.Files.Single(f => f.Path == "stages/spec.md");
        TextSearch.Find(ws.Files, "zebra-unsaved").IsEmpty.Should().BeTrue();

        spec.Text += "\nA zebra-unsaved line\n";
        spec.IsDirty.Should().BeTrue();
        var result = TextSearch.Find(ws.Files, "zebra-unsaved");
        result.Summary.Should().Be("1 line in 1 file");
        result.Matches.Single().Should().Match<TextMatch>(m => m.File == spec && m.Text == "A zebra-unsaved line");

        // Text removed but not saved is no longer found.
        TextSearch.Find(ws.Files, "reviewer").LineCount.Should().Be(4);
        spec.Text = spec.Text.Replace("reviewer", "checker");
        TextSearch.Find(ws.Files, "reviewer").Summary.Should().Be("3 lines in 2 files");
    }

    [Test]
    public void Skips_borrowed_files_and_short_queries()
    {
        var own = new FactoryFile("workers/a/worker.md", "uses the secret");
        var borrowed = FactoryFile.Borrowed("uno", "workers/b/worker.md", "uses the secret too");
        TextSearch.Find([own, borrowed], "secret").Matches.Select(m => m.File).Should().Equal(own);

        TextSearch.Find([own], "s").IsEmpty.Should().BeTrue();
        TextSearch.Find([own], " ").IsEmpty.Should().BeTrue();
        TextSearch.Find(Acme.Files, "zzz").IsEmpty.Should().BeTrue();
    }
}
