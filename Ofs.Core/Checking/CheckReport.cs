using System.Text;
using Ofs.Core.Compare;
using Ofs.Core.Model;

namespace Ofs.Core.Checking;

public sealed class ReportOptions
{
    /// <summary>Prefix that turns a repository path into a link, such as https://github.com/o/r/blob/&lt;sha&gt;/.</summary>
    public string? FileLinkBase { get; init; }

    /// <summary>The most problems listed per factory; the rest are counted.</summary>
    public int MaxProblems { get; init; } = 25;

    /// <summary>The most changes listed per factory; the rest are counted.</summary>
    public int MaxChanges { get; init; } = 40;

    /// <summary>Diagrams with more stages than this are left out: they would be too small to read.</summary>
    public int MaxDiagramStages { get; init; } = 40;

    /// <summary>A link to see a factory in OFS Studio (see <see cref="CheckReport.StudioLinkTo"/>), or null for none.</summary>
    public Func<CheckedFactory, string?>? StudioLink { get; init; }

    /// <summary>
    /// GitHub refuses comments over 65,536 characters: past this length the report leaves out its diagrams, then
    /// lists less.
    /// </summary>
    public int MaxLength { get; init; } = 60_000;

    internal bool Diagrams { get; init; } = true;
}

/// <summary>
/// Writes what <see cref="FactoryChecker"/> found: a Markdown report for a pull request comment or a job summary,
/// with the blueprint's changes drawn as a Mermaid diagram (GitHub draws those), and GitHub Actions annotations.
/// </summary>
public static class CheckReport
{
    /// <summary>Starts every report, so a later run can find its comment and update it.</summary>
    public const string Marker = "<!-- ofs-check -->";

    public const string StudioUrl = "https://matttanguayuno.github.io/ofs-studio/";

    // GitHub's own colors for added, removed and changed lines.
    private const string Green = "#1a7f37";
    private const string Red = "#cf222e";
    private const string Amber = "#9a6700";

    public static string Markdown(IReadOnlyList<CheckedFactory> factories, ReportOptions? options = null)
    {
        options ??= new ReportOptions();
        var full = Write(factories, options);
        if (full.Length <= options.MaxLength) return full;
        var compact = Write(factories, new ReportOptions
        {
            FileLinkBase = options.FileLinkBase,
            StudioLink = options.StudioLink,
            MaxProblems = Math.Min(options.MaxProblems, 10),
            MaxChanges = Math.Min(options.MaxChanges, 15),
            Diagrams = false,
        });
        return compact.Length <= options.MaxLength ? compact : compact[..options.MaxLength] + "\n\n…the rest is cut off: GitHub limits the length of a comment.";
    }

    /// <summary>
    /// A link that opens a GitHub link in OFS Studio: a pull request opens on its changes. With
    /// <paramref name="factory"/>, the factory in that folder is the one opened when the repository has several.
    /// </summary>
    public static string StudioLinkTo(string gitHubUrl, string? factory) =>
        $"{StudioUrl}?open={Uri.EscapeDataString(gitHubUrl)}" + (factory is { Length: > 0 } ? $"&factory={Uri.EscapeDataString(factory)}" : "");

    private static string Write(IReadOnlyList<CheckedFactory> factories, ReportOptions options)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Marker);
        sb.AppendLine("## Factory check");
        sb.AppendLine();
        sb.AppendLine(Headline(factories));
        foreach (var f in factories)
        {
            sb.AppendLine();
            WriteFactory(sb, f, options);
        }

        sb.AppendLine();
        sb.AppendLine($"<sub>Checked with [OFS Studio]({StudioUrl}) against the [Open Factory Spec {FactoryModel.SpecVersion}](https://github.com/warpdotdev/open-factory-spec): every file against the spec's schemas, plus the rules that span files.</sub>");
        return sb.ToString();
    }

    /// <summary>One line that says how it went.</summary>
    public static string Headline(IReadOnlyList<CheckedFactory> factories)
    {
        if (factories.Count == 0) return "No factory found: no folder here has a `factory.yaml`.";
        var present = factories.Where(f => !f.IsRemoved).ToList();
        var errors = present.Sum(f => f.ErrorCount);
        var warnings = present.Sum(f => f.WarningCount);
        var what = present.Count == 1 ? "1 factory" : $"{present.Count} factories";
        if (present.Count == 0) return factories.Count == 1 ? "The factory was removed." : "Every factory was removed.";
        if (errors > 0)
        {
            var broken = present.Count(f => f.ErrorCount > 0);
            return $"❌ **{Count(errors, "error")}**{(warnings > 0 ? $" and {Count(warnings, "warning")}" : "")}"
                + (present.Count == 1 ? "." : $" in {broken} of {what}.") + " Fix the errors before merging.";
        }

        if (warnings > 0) return $"⚠️ **No errors**, {Count(warnings, "warning")} in {what}.";
        return present.Count == 1 ? "✅ **The factory is valid.**" : $"✅ **All {what} are valid.**";
    }

    private static void WriteFactory(StringBuilder sb, CheckedFactory f, ReportOptions options)
    {
        var icon = f.IsRemoved ? "🗑️" : f.ErrorCount > 0 ? "❌" : f.WarningCount > 0 ? "⚠️" : "✅";
        sb.AppendLine($"### {icon} {Md(f.Name)} · `{(f.Folder.Length == 0 ? "/" : f.Folder)}`");
        sb.AppendLine();
        if (f.IsRemoved)
        {
            sb.AppendLine("This factory was removed.");
            return;
        }

        var studio = !f.IsRemoved && options.StudioLink?.Invoke(f) is { } url
            ? $" [{(f.Comparison is { IsEmpty: false } ? "See the changes in OFS Studio" : "See it in OFS Studio")}]({url})"
            : "";
        sb.AppendLine((f.ErrorCount + f.WarningCount == 0
            ? $"Valid: every file matches the Open Factory Spec {FactoryModel.SpecVersion}."
            : $"{Count(f.ErrorCount, "error")}, {Count(f.WarningCount, "warning")}.") + (f.IsNew ? " This factory is new." : "") + studio);
        WriteProblems(sb, f, options);

        if (options.Diagrams && f.IsNew && f.After!.Model.Blueprint is { Root.IsOpaque: false } bp && Diagram(bp.Root, null, options) is { } fresh)
        {
            sb.AppendLine();
            sb.AppendLine("#### Its blueprint");
            sb.AppendLine();
            sb.AppendLine(fresh);
        }

        if (f.Comparison is { IsEmpty: false } cmp) WriteChanges(sb, cmp, options);
    }

    private static void WriteProblems(StringBuilder sb, CheckedFactory f, ReportOptions options)
    {
        var problems = f.Problems.Where(d => d.Severity != Severity.Info)
            .OrderBy(d => d.Severity).ThenBy(d => d.FilePath, StringComparer.Ordinal).ThenBy(d => d.Line).ToList();
        if (problems.Count == 0) return;
        sb.AppendLine();
        sb.AppendLine("| | Where | Problem |");
        sb.AppendLine("|---|---|---|");
        foreach (var d in problems.Take(options.MaxProblems))
        {
            sb.AppendLine($"| {(d.Severity == Severity.Error ? "❌" : "⚠️")} | {Where(f, d, options)} | {Cell(d.Message)} |");
        }

        if (problems.Count > options.MaxProblems) sb.AppendLine($"\nAnd {problems.Count - options.MaxProblems} more.");
    }

    private static string Where(CheckedFactory f, Diagnostic d, ReportOptions options)
    {
        if (d.FilePath is null) return "";
        var label = d.Line > 0 ? $"{d.FilePath}:{d.Line}" : d.FilePath;
        if (f.RepoPath(d.FilePath) is not { } path) return $"`{Cell(label)}` (borrowed)";
        if (options.FileLinkBase is null) return $"`{Cell(label)}`";
        return $"[`{Cell(label)}`]({options.FileLinkBase}{Uri.EscapeDataString(path).Replace("%2F", "/")}{(d.Line > 0 ? $"#L{d.Line}" : "")})";
    }

    private static void WriteChanges(StringBuilder sb, FactoryComparison cmp, ReportOptions options)
    {
        sb.AppendLine();
        sb.AppendLine("#### What changed");

        // The top level of the blueprint, then each sub-workflow that changed, folded.
        if (options.Diagrams && cmp.Blueprint is { } top && top.ChangeCount > 0 && Diagram(top.Merged, top, options) is { } diagram)
        {
            sb.AppendLine();
            sb.AppendLine(diagram);
            sb.AppendLine();
            sb.AppendLine("🟩 new · 🟥 removed · 🟨 changed · ⬜ dashed: uses something that changed");
        }

        foreach (var inner in options.Diagrams ? cmp.Blueprint?.All().Skip(1).Where(s => s.ChangeCount > 0) ?? [] : [])
        {
            if (Diagram(inner.Merged, inner, options) is not { } d) continue;
            sb.AppendLine();
            sb.AppendLine($"<details><summary>Inside {Md(inner.Title)}</summary>");
            sb.AppendLine();
            sb.AppendLine(d);
            sb.AppendLine();
            sb.AppendLine("</details>");
        }

        sb.AppendLine();
        string? group = null;
        foreach (var item in cmp.Items.Take(options.MaxChanges))
        {
            if (item.Group != group)
            {
                group = item.Group;
                sb.AppendLine($"- **{Md(group)}**");
            }

            var mark = item.Kind switch { ChangeKind.Added => "🟩", ChangeKind.Removed => "🟥", _ => "🟨" };
            sb.AppendLine($"  - {mark} {Md(item.Title)}{(string.IsNullOrWhiteSpace(item.Detail) ? "" : $": {Md(OneLine(item.Detail!))}")}");
        }

        if (cmp.Items.Count > options.MaxChanges) sb.AppendLine($"\nAnd {cmp.Items.Count - options.MaxChanges} more.");
    }

    // ---- the diagram -------------------------------------------------------------------------------------------

    /// <summary>
    /// A Mermaid flowchart of one level of a blueprint. With <paramref name="cmp"/>, the level is the merged one and
    /// new, removed and changed stages and paths are colored. Null when it would be too big to read.
    /// </summary>
    public static string? Diagram(BlueprintScope scope, ScopeComparison? cmp, ReportOptions? options = null)
    {
        options ??= new ReportOptions();
        if (scope.Stages.Count == 0 || scope.Stages.Count > options.MaxDiagramStages) return null;

        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < scope.Stages.Count; i++) ids[scope.Stages[i].Name] = $"s{i + 1}";
        var lines = new List<string> { "```mermaid", "flowchart TD", "  start([Start])" };
        var classes = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var linkStyles = new List<string>();
        var usesEnd = false;

        foreach (var st in scope.Stages)
        {
            var mark = cmp is null ? null : Mark(cmp.StageState(st.Name), cmp.Related(st.Name).Count > 0);
            var label = Esc(Short(st.Title, 40));
            var second = new List<string>();
            if ((st.Nested?.Worker ?? st.Worker) is { } worker) second.Add(Esc(worker));
            if (st.Nested is { } inside) second.Add($"{inside.Stages.Count} stages inside");
            if (st.Gates.Count > 0) second.Add(st.Gates.Count == 1 ? "1 gate" : $"{st.Gates.Count} gates");
            if (mark is not null) second.Add(MarkWord(mark));
            if (second.Count > 0) label += "<br/>" + string.Join(" · ", second);
            var id = ids[st.Name];
            lines.Add(st.Nested is not null ? $"  {id}[[\"{label}\"]]" : $"  {id}[\"{label}\"]");
            if (mark is not null) (classes.TryGetValue(mark, out var l) ? l : classes[mark] = []).Add(id);
        }

        var edgeIndex = 0;
        void Edge(string from, BlueprintEdge e, string? fromStage)
        {
            string to;
            if (e.Target == "end")
            {
                to = "done";
                usesEnd = true;
            }
            else if (!ids.TryGetValue(e.Target, out to!)) return;

            var change = cmp?.EdgeState(e);
            var kind = change?.Kind ?? (fromStage is not null && cmp?.StageState(fromStage) is { Kind: not ChangeKind.Changed } s ? s.Kind : (ChangeKind?)null);
            var arrow = kind switch { ChangeKind.Added => "==>", ChangeKind.Removed => "-.->", _ => "-->" };
            // On a comparison, only changed paths keep their condition's words (the list below has them all):
            // the others show their order, which is enough to follow the flow.
            var number = e.IsConditional ? $"{e.Index + 1}" : null;
            var when = e.When is not { Length: > 0 } w ? null
                : cmp is not null && kind is null ? number
                : Esc((number is null ? "" : $"{number}. ") + Short(w, cmp is null ? 30 : 36));
            lines.Add(when is null ? $"  {from} {arrow} {to}" : $"  {from} {arrow}|\"{when}\"| {to}");
            if (kind is { } k) linkStyles.Add($"  linkStyle {edgeIndex} stroke:{(k == ChangeKind.Added ? Green : k == ChangeKind.Removed ? Red : Amber)},stroke-width:2px");
            edgeIndex++;
        }

        foreach (var e in scope.StartEdges) Edge("start", e, null);
        foreach (var st in scope.Stages)
        {
            foreach (var e in st.Edges) Edge(ids[st.Name], e, st.Name);
        }

        if (usesEnd) lines.Insert(3, "  done([End])");
        lines.Add($"  classDef added fill:#dafbe1,stroke:{Green},color:{Green},stroke-width:2px");
        lines.Add($"  classDef removed fill:#ffebe9,stroke:{Red},color:{Red},stroke-width:2px,stroke-dasharray:5 3");
        lines.Add($"  classDef changed fill:#fff8c5,stroke:{Amber},color:#7d4e00,stroke-width:2px");
        lines.Add($"  classDef affected stroke:{Amber},stroke-dasharray:4 3");
        foreach (var (cls, members) in classes) lines.Add($"  class {string.Join(',', members)} {cls}");
        lines.AddRange(linkStyles);
        lines.Add("```");
        return string.Join('\n', lines);
    }

    private static string? Mark(StageChange? change, bool related) => change switch
    {
        { Kind: ChangeKind.Added } => "added",
        { Kind: ChangeKind.Removed } => "removed",
        { Fields.Count: > 0 } => "changed",
        { InsideCount: > 0 } => "changed",
        _ => related ? "affected" : null,
    };

    private static string MarkWord(string mark) => mark switch
    {
        "added" => "new",
        "removed" => "removed",
        "changed" => "changed",
        _ => "uses a change",
    };

    // ---- GitHub Actions annotations -------------------------------------------------------------------------------

    /// <summary>
    /// Workflow commands that put each problem on its file and line in the pull request's "Files changed" tab.
    /// Problems in borrowed files, which aren't in the repository, are attached to factory.yaml.
    /// </summary>
    public static IEnumerable<string> Annotations(CheckedFactory f)
    {
        foreach (var d in f.Problems.Where(d => d.Severity != Severity.Info))
        {
            var level = d.Severity == Severity.Error ? "error" : "warning";
            var path = f.RepoPath(d.FilePath);
            var message = path is null && d.FilePath is not null ? $"{d.Message} (in the borrowed file {d.FilePath})" : d.Message;
            var props = new List<string> { $"file={Prop(path ?? f.RepoPath("factory.yaml")!)}" };
            if (path is not null && d.Line > 0)
            {
                props.Add($"line={d.Line}");
                if (d.Column > 0) props.Add($"col={d.Column}");
            }

            props.Add($"title={Prop($"Factory check: {d.Code}")}");
            yield return $"::{level} {string.Join(',', props)}::{Data(message)}";
        }
    }

    private static string Data(string s) => s.Replace("%", "%25").Replace("\r", "%0D").Replace("\n", "%0A");

    private static string Prop(string s) => Data(s).Replace(":", "%3A").Replace(",", "%2C");

    // ---- text helpers -------------------------------------------------------------------------------------------

    private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";

    private static string OneLine(string s) => string.Join(' ', s.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries)).Trim();

    private static string Short(string s, int max)
    {
        var one = OneLine(s);
        return one.Length <= max ? one : one[..(max - 1)].TrimEnd() + "…";
    }

    /// <summary>Text that Markdown shows as it is.</summary>
    private static string Md(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (c is '\\' or '*' or '_' or '`' or '[' or ']' or '<' or '>' or '|' or '#') sb.Append('\\');
            sb.Append(c);
        }

        return sb.ToString();
    }

    /// <summary>Text for a Markdown table cell.</summary>
    private static string Cell(string s) => OneLine(s).Replace("|", "\\|").Replace("<", "&lt;").Replace(">", "&gt;");

    /// <summary>Text inside a quoted Mermaid label: Mermaid reads #code; as a character.</summary>
    private static string Esc(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            sb.Append(c switch
            {
                '"' => "#34;",
                '&' => "#38;",
                '<' => "#60;",
                '>' => "#62;",
                '#' => "#35;",
                '|' => "#124;",
                _ => c.ToString(),
            });
        }

        return sb.ToString();
    }
}
