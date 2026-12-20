using System.Windows.Input;
using Ofs.Core;
using Ofs.Core.Compare;
using Ofs.Core.Graph;
using Ofs.Core.Model;
using OfsStudio.Services;

namespace OfsStudio.ViewModels;

/// <summary>Turns one level of a blueprint into what the canvas draws: cards, labels and, when comparing, marks.</summary>
public static class GraphBuilder
{
    /// <param name="scope">The level to draw.</param>
    /// <param name="palette">Worker colors.</param>
    /// <param name="openScope">Opens a sub-workflow (given the stage name).</param>
    /// <param name="diagnostics">Problems in factory.yaml, counted on each card. None on a comparison.</param>
    /// <param name="comparison">When set, <paramref name="scope"/> is its merged level and every card and path is marked.</param>
    /// <param name="automations">Automations that start work at this level, drawn as tags above what they start.</param>
    /// <param name="openAutomation">Opens an automation (given its file path) on double-click of its tag.</param>
    public static BlueprintGraph Build(BlueprintScope scope, WorkerPalette palette, ICommand? openScope,
        IReadOnlyList<Diagnostic>? diagnostics = null, ScopeComparison? comparison = null,
        IReadOnlyList<AutomationEntry>? automations = null, ICommand? openAutomation = null)
    {
        var entries = automations?.ToDictionary(a => a.Id, StringComparer.Ordinal) ?? [];
        var layout = BlueprintLayout.Compute(scope, entries: entries.Values.Select(a => new LayoutEntry(a.Id, a.Stage)).ToList());
        var editable = comparison is null && !scope.IsBorrowed;
        var nodes = new Dictionary<string, StageNodeViewModel>(StringComparer.Ordinal);
        foreach (var n in layout.Nodes)
        {
            if (n.Kind == NodeKind.Entry)
            {
                var a = entries[n.Id];
                nodes[n.Id] = new StageNodeViewModel
                {
                    Id = n.Id, Kind = n.Kind, Title = a.Title, Glyph = a.Glyph, Automation = a, IsEditable = false, OpenCommand = openAutomation,
                    Tooltip = a.Tooltip(scope), IsDisabled = !a.Enabled, ErrorCount = a.ErrorCount, Diff = a.Diff,
                    DiffTooltip = a.Diff switch
                    {
                        DiffMark.Added => "This automation is new",
                        DiffMark.Removed => "This automation was removed",
                        DiffMark.None => null,
                        _ => "This automation changed",
                    },
                };
                continue;
            }

            if (n.Kind == NodeKind.Start)
            {
                nodes[n.Id] = new StageNodeViewModel
                {
                    Id = n.Id, Kind = n.Kind, Title = "Start", Glyph = Glyphs.Start,
                    WorkerText = scope.Worker, WorkerBrush = palette.BrushFor(scope.Worker), IsEditable = editable,
                };
                continue;
            }

            if (n.Kind == NodeKind.End)
            {
                nodes[n.Id] = new StageNodeViewModel { Id = n.Id, Kind = n.Kind, Title = "End", Glyph = Glyphs.End, IsEditable = editable };
                continue;
            }

            var st = n.Stage!;
            var chips = new List<ChipViewModel>();
            if (ChangedHere(st) is { } changed)
                chips.Add(new ChipViewModel(ChipKind.Changed, Glyphs.Edit, "Changed here", changed));
            foreach (var g in st.Gates)
            {
                chips.Add(new ChipViewModel(ChipKind.Gate, Glyphs.Gate, $"Gate · {BlueprintStage.Humanize(g.Name)}",
                    g.When is null ? $"{g.Name}: always opens" : $"{g.Name}: opens when {g.When}"));
            }

            if (st.Kind == StageKind.Scope && st.Nested is not null)
                chips.Add(new ChipViewModel(ChipKind.Scope, Glyphs.Scope, $"{st.Nested.Stages.Count} stages inside", "A sub-workflow. Press Open, or double-click the box, to see the stages inside."));
            if (st.Kind == StageKind.Imported && st.Nested is { } borrowed)
                chips.Add(new ChipViewModel(ChipKind.Shared, Glyphs.Import, $"Borrowed · {borrowed.Stages.Count} stages",
                    $"These stages come from {st.Extends}.\nPress Open, or double-click the box, to see them."));
            else if (st.Kind == StageKind.Imported)
                chips.Add(new ChipViewModel(ChipKind.Shared, Glyphs.Import, $"extends {st.Extends}"));
            if (st.PromptFile is { } pf)
                chips.Add(new ChipViewModel(ChipKind.File, Glyphs.Document, pf));

            var errors = diagnostics?.Count(d => d.Severity == Severity.Error && DiagnosticMatch.Stage(d, st.Name)) ?? 0;
            var worker = st.Kind == StageKind.Imported ? st.Nested?.Worker : st.Worker;
            nodes[n.Id] = new StageNodeViewModel
            {
                Id = n.Id,
                Kind = n.Kind,
                Stage = st,
                Title = st.Title,
                Key = st.DisplayName is null && st.Title.Equals(st.Name, StringComparison.OrdinalIgnoreCase) ? null : st.Name,
                Glyph = st.Kind switch { StageKind.Scope => Glyphs.Scope, StageKind.Imported => Glyphs.Import, _ => Glyphs.Worker },
                WorkerText = worker,
                WorkerBrush = palette.BrushFor(worker),
                WorkerTint = palette.TintFor(worker),
                ModeText = st.Kind != StageKind.Leaf ? (st.Nested is not null ? "leads sub-workflow" : null) : st.RunsInline ? "inline" : "child run",
                Chips = chips,
                ErrorCount = errors,
                OpenScopeCommand = st.Nested is not null ? openScope : null,
                IsEditable = editable,
                Diff = comparison is null ? DiffMark.None : Mark(comparison.StageState(st.Name), comparison.Related(st.Name)),
                DiffNote = comparison is null ? null : RelatedNote(comparison.StageState(st.Name), comparison.Related(st.Name)),
                DiffTooltip = comparison is null ? null : RelatedTooltip(comparison.Related(st.Name)),
            };
        }

        if (comparison is not null && nodes.TryGetValue(LayoutNode.StartId, out var start)
            && (comparison.LeadWorker is not null || comparison.Related(FactoryComparison.StartKey).Count > 0))
        {
            var related = comparison.Related(FactoryComparison.StartKey);
            var lead = comparison.LeadWorker is not null;
            nodes[LayoutNode.StartId] = new StageNodeViewModel
            {
                Id = start.Id, Kind = start.Kind, Title = start.Title, Glyph = start.Glyph,
                WorkerText = start.WorkerText, WorkerBrush = start.WorkerBrush, IsEditable = false,
                Diff = lead ? DiffMark.Changed : DiffMark.Affected,
                DiffNote = lead ? "Lead changed" : Note(related),
                DiffTooltip = lead ? "The worker that leads this level changed" : RelatedTooltip(related),
            };
        }

        var labels = new Dictionary<LayoutEdge, EdgeLabelViewModel>();
        var edgeDiffs = new Dictionary<LayoutEdge, DiffMark>();
        foreach (var e in layout.Edges)
        {
            // The path from an automation's tag takes the tag's mark: new, removed or changed.
            if (e.Style == EdgeStyle.Entry)
            {
                if (nodes.GetValueOrDefault(e.From.Id)?.Diff is { } em and not DiffMark.None) edgeDiffs[e] = em;
                continue;
            }

            var change = comparison is not null && e.Edge is { } be ? comparison.EdgeState(be) : null;
            var mark = change is null ? DiffMark.None : DiffMarks.From(change.Kind);
            if (mark != DiffMark.None) edgeDiffs[e] = mark;
            if (e.LabelAt is null) continue;

            var target = e.To.Kind == NodeKind.End ? "end" : e.To.Id;
            var tooltip = $"{e.Order}. {e.When}\n→ {target}";
            if (change is { Kind: ChangeKind.Changed }) tooltip += $"\nWas: {change.WhenBefore ?? "always"}";
            else if (change is { Kind: ChangeKind.Added }) tooltip += "\nNew path";
            else if (change is { Kind: ChangeKind.Removed }) tooltip += "\nThis path was removed";
            labels[e] = new EdgeLabelViewModel
            {
                Text = e.When ?? "",
                Order = e.Order,
                IsLoop = e.Style == EdgeStyle.Loop,
                Tooltip = tooltip,
                Diff = mark,
            };
        }

        return new BlueprintGraph { Layout = layout, Nodes = nodes, Labels = labels, EdgeDiffs = edgeDiffs };
    }

    /// <summary>What this factory changed on a borrowed stage, one line each, or null when nothing.</summary>
    internal static string? ChangedHere(BlueprintStage st)
    {
        var lines = new List<string>();
        if (st.SharedWorker is { } shared) lines.Add($"Done by {st.Worker}, this factory's worker based on {shared}");
        lines.AddRange(st.Changes);
        return lines.Count == 0 ? null : "Changed in this factory:\n" + string.Join("\n", lines);
    }

    private static DiffMark StageMark(StageChange? change) => change switch
    {
        null => DiffMark.None,
        { Kind: ChangeKind.Added } => DiffMark.Added,
        { Kind: ChangeKind.Removed } => DiffMark.Removed,
        { Fields.Count: > 0 } => DiffMark.Changed,
        { InsideCount: > 0 } => DiffMark.ChangedInside,
        _ => DiffMark.None,
    };

    /// <summary>The stage's own change, or else whether something it uses changed.</summary>
    private static DiffMark Mark(StageChange? change, IReadOnlyList<RelatedChange> related) =>
        StageMark(change) is var own && own != DiffMark.None ? own : related.Count > 0 ? DiffMark.Affected : DiffMark.None;

    private static string? RelatedNote(StageChange? change, IReadOnlyList<RelatedChange> related) =>
        StageMark(change) == DiffMark.None && related.Count > 0 ? Note(related) : null;

    /// <summary>"Worker changed", "3 automations changed", "Worker &amp; skill changed", or "4 related changes".</summary>
    private static string Note(IReadOnlyList<RelatedChange> related)
    {
        var kinds = related.Select(r => r.Kind).Distinct().ToList();
        return kinds.Count switch
        {
            1 when related.Count > 1 => $"{related.Count} {kinds[0].ToLowerInvariant()}s changed",
            1 => $"{kinds[0]} changed",
            2 => $"{kinds[0]} & {kinds[1].ToLowerInvariant()} changed",
            _ => $"{related.Count} related changes",
        };
    }

    private static string? RelatedTooltip(IReadOnlyList<RelatedChange> related) =>
        related.Count == 0 ? null : string.Join("\n", related.Select(r => r.Text)) + "\nClick the stage to see the changes.";
}
