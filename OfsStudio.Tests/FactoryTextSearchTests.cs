using Ofs.Core.Workspace;

namespace OfsStudio.Tests;

public class FactoryTextSearchTests
{
    [Test]
    public void Finds_lines_ignoring_case_with_one_based_line_numbers_and_trimmed_text()
    {
        var file = new FactoryFile("workers/reviewer/worker.md", "first\n  ReViEwEr role  \nlast");

        var result = FactoryTextSearch.Find([file], "reviewer");

        result.LineCount.Should().Be(1);
        result.FileCount.Should().Be(1);
        result.Matches.Should().ContainSingle().Which.Should().Be(new FactoryTextMatch(file, 2, "ReViEwEr role"));
    }

    [Test]
    public void Limits_the_display_to_the_first_100_lines_but_keeps_total_counts()
    {
        var file = new FactoryFile("factory.yaml", string.Join('\n', Enumerable.Repeat("worker: reviewer", 101)));

        var result = FactoryTextSearch.Find([file], "reviewer");

        result.LineCount.Should().Be(101);
        result.FileCount.Should().Be(1);
        result.Matches.Should().HaveCount(100);
        result.Matches.Last().Line.Should().Be(100);
        result.IsTruncated.Should().BeTrue();
    }

    [Test]
    public void Searches_current_unsaved_text_and_excludes_borrowed_files()
    {
        var local = new FactoryFile("factory.yaml", "worker: builder");
        var borrowed = FactoryFile.Borrowed("uno", "workers/reviewer/worker.md", "worker: reviewer");
        local.Text = "worker: reviewer";

        var result = FactoryTextSearch.Find([local, borrowed], "REVIEWER");

        result.LineCount.Should().Be(1);
        result.FileCount.Should().Be(1);
        result.Matches.Should().ContainSingle().Which.File.Should().Be(local);
        local.IsDirty.Should().BeTrue();
    }
}
