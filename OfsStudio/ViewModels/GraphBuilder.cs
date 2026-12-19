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
    public static BlueprintGraph Build(BlueprintScope scope, WorkerPalette palette, ICommand? openScope,
        IReadOnlyList<Diagnostic>? diagnostics = null, ScopeComparison? comparison = null)
    {
        var layout = BlueprintLayout.Compute(scope);
        var editable = comparison is null;
        var nodes = new Dictionary<string, StageNodeViewModel>(StringComparer.Ordinal);
        foreach (var n in layout.Nodes)
        {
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
            foreach (var g in st.Gates)
            {
                chips.Add(new ChipViewModel(ChipKind.Gate, Glyphs.Gate, $"Gate · {BlueprintStage.Humanize(g.Name)}",
                    g.When is null ? $"{g.Name}: always opens" : $"{g.Name}: opens when {g.When}"));
            }

            if (st.Kind == StageKind.Scope && st.Nested is not null)
                chips.Add(new ChipViewModel(ChipKind.Scope, Glyphs.Scope, $"Sub-workflow · {st.Nested.Stages.Count} stages", "Double-click to see the stages inside"));
            if (st.Kind == StageKind.Imported)
                chips.Add(new ChipViewModel(ChipKind.Shared, Glyphs.Import, $"extends {st.Extends}"));
            if (st.PromptFile is { } pf)
                chips.Add(new ChipViewModel(ChipKind.File, Glyphs.Document, pf));

            var errors = diagnostics?.Count(d => d.Severity == Severity.Error && DiagnosticMatch.Stage(d, st.Name)) ?? 0;
            var worker = st.Kind == StageKind.Imported ? null : st.Worker;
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
                ModeText = st.Kind != StageKind.Leaf ? (st.Kind == StageKind.Scope ? "leads sub-workflow" : null) : st.RunsInline ? "inline" : "child run",
                Chips = chips,
                ErrorCount = errors,
                OpenScopeCommand = st.Kind == StageKind.Scope ? openScope : null,
                IsEditable = editable,
                Diff = comparison is null ? DiffMark.None : StageMark(comparison.StageState(st.Name)),
            };
        }

        if (comparison?.LeadWorker is not null && nodes.TryGetValue(LayoutNode.StartId, out var start))
        {
            nodes[LayoutNode.StartId] = new StageNodeViewModel
            {
                Id = start.Id, Kind = start.Kind, Title = start.Title, Glyph = start.Glyph,
                WorkerText = start.WorkerText, WorkerBrush = start.WorkerBrush, IsEditable = false, Diff = DiffMark.Changed,
            };
        }

        var labels = new Dictionary<LayoutEdge, EdgeLabelViewModel>();
        var edgeDiffs = new Dictionary<LayoutEdge, DiffMark>();
        foreach (var e in layout.Edges)
        {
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

    private static DiffMark StageMark(StageChange? change) => change switch
    {
        null => DiffMark.None,
        { Kind: ChangeKind.Added } => DiffMark.Added,
        { Kind: ChangeKind.Removed } => DiffMark.Removed,
        { Fields.Count: > 0 } => DiffMark.Changed,
        { InsideCount: > 0 } => DiffMark.ChangedInside,
        _ => DiffMark.None,
    };
}
