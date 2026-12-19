using System.Collections.ObjectModel;
using Ofs.Core;
using Ofs.Core.Editing;
using Ofs.Core.Graph;
using Ofs.Core.Model;

namespace OfsStudio.ViewModels;

[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class BlueprintViewModel : ObservableObject
{
    private readonly IStudioHost _host;

    /// <summary>Key path of the scope being shown (survives re-analysis).</summary>
    private object[] _scopePath = ["blueprint"];

    public BlueprintViewModel(IStudioHost host)
    {
        _host = host;
        Inspector = new StageInspectorViewModel(host, this);
    }

    public StageInspectorViewModel Inspector { get; }

    public IRelayCommand UndoCommand => _host.UndoCommand;

    public ObservableCollection<BreadcrumbItem> Breadcrumbs { get; } = [];

    public ObservableCollection<LegendItem> Legend { get; } = [];

    [ObservableProperty]
    private BlueprintGraph? _graph;

    [ObservableProperty]
    private BlueprintScope? _scope;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoBlueprint))]
    private bool _hasBlueprint;

    public bool HasNoBlueprint => !HasBlueprint;

    [ObservableProperty]
    private string _emptyTitle = "";

    [ObservableProperty]
    private string _emptyMessage = "";

    [ObservableProperty]
    private bool _canCreateBlueprint;

    [ObservableProperty]
    private string? _selectedId;

    [ObservableProperty]
    private string _scopeSummary = "";

    public bool IsNested => _scopePath.Length > 1;

    /// <summary>Which level of the diagram is shown, for back navigation.</summary>
    public object[] ScopePath => _scopePath;

    partial void OnSelectedIdChanged(string? value)
    {
        if (Graph is not null)
        {
            foreach (var n in Graph.Nodes.Values) n.IsSelected = n.Id == value;
            foreach (var (edge, label) in Graph.Labels) label.IsHighlighted = edge.From.Id == value || edge.To.Id == value;
        }

        Inspector.Show(Scope, value is null || Scope is null ? null : value == LayoutNode.StartId ? "start" : Scope.Find(value)?.Name);
    }

    public void Refresh()
    {
        var model = _host.Analysis?.Model;
        var bp = model?.Blueprint;
        HasBlueprint = bp is not null && bp.Root.Extends is null;
        CanCreateBlueprint = model?.FactoryYaml?.Root is not null && bp is null;
        if (bp is null || model is null)
        {
            EmptyTitle = "No blueprint";
            EmptyMessage = model?.FactoryYaml?.Error is not null
                ? "factory.yaml has a YAML error. Fix it in the editor to see the blueprint."
                : "This factory has no blueprint: the foreman decides how work gets done. Add a blueprint to define stages, transitions and human gates.";
            Graph = null;
            Scope = null;
            Breadcrumbs.Clear();
            Legend.Clear();
            Inspector.Show(null, null);
            return;
        }

        if (bp.Root.Extends is { } ext)
        {
            EmptyTitle = "Shared blueprint";
            EmptyMessage = $"This blueprint extends '{ext}'. Shared components are resolved by the runtime, so the imported graph cannot be drawn offline.";
            Graph = null;
            Scope = null;
            Breadcrumbs.Clear();
            Inspector.Show(null, null);
            return;
        }

        var scope = bp.AllScopes().FirstOrDefault(s => s.Path.SequenceEqual(_scopePath)) ?? bp.Root;
        _scopePath = scope.Path;
        Scope = scope;
        OnPropertyChanged(nameof(IsNested));

        Breadcrumbs.Clear();
        var chain = scope.Ancestry().Reverse().ToList();
        for (var i = 0; i < chain.Count; i++)
        {
            Breadcrumbs.Add(new BreadcrumbItem(i == 0 ? "Blueprint" : chain[i].Title, chain[i], i == chain.Count - 1, NavigateToCommand));
        }

        Legend.Clear();
        foreach (var g in scope.Stages.Where(s => s.Worker is not null).GroupBy(s => s.Worker!))
        {
            Legend.Add(new LegendItem(g.Key, _host.Palette.BrushFor(g.Key), g.Count()));
        }

        var gates = scope.Stages.Sum(s => s.Gates.Count);
        ScopeSummary = $"{scope.Stages.Count} stages · {gates} {(gates == 1 ? "gate" : "gates")} · led by {scope.Worker ?? "?"}";

        Graph = BuildGraph(scope, _host.Analysis!);
        var keep = SelectedId;
        if (keep is not null && !Graph.Nodes.ContainsKey(keep)) keep = null;
        SelectedId = null;
        SelectedId = keep;
        if (keep is null) Inspector.Show(scope, null);
    }

    private BlueprintGraph BuildGraph(BlueprintScope scope, AnalysisResult analysis)
    {
        var layout = BlueprintLayout.Compute(scope);
        var factoryDiags = analysis.For("factory.yaml").ToList();
        var nodes = new Dictionary<string, StageNodeViewModel>(StringComparer.Ordinal);
        foreach (var n in layout.Nodes)
        {
            if (n.Kind == NodeKind.Start)
            {
                nodes[n.Id] = new StageNodeViewModel
                {
                    Id = n.Id, Kind = n.Kind, Title = "Start", Glyph = Glyphs.Start,
                    WorkerText = scope.Worker, WorkerBrush = _host.Palette.BrushFor(scope.Worker),
                };
                continue;
            }

            if (n.Kind == NodeKind.End)
            {
                nodes[n.Id] = new StageNodeViewModel { Id = n.Id, Kind = n.Kind, Title = "End", Glyph = Glyphs.End };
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

            var errors = factoryDiags.Count(d => d.Severity == Severity.Error && DiagnosticMatch.Stage(d, st.Name));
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
                WorkerBrush = _host.Palette.BrushFor(worker),
                WorkerTint = _host.Palette.TintFor(worker),
                ModeText = st.Kind != StageKind.Leaf ? (st.Kind == StageKind.Scope ? "leads sub-workflow" : null) : st.RunsInline ? "inline" : "child run",
                Chips = chips,
                ErrorCount = errors,
                OpenScopeCommand = st.Kind == StageKind.Scope ? OpenScopeCommand : null,
            };
        }

        var labels = new Dictionary<LayoutEdge, EdgeLabelViewModel>();
        foreach (var e in layout.Edges.Where(e => e.LabelAt is not null))
        {
            labels[e] = new EdgeLabelViewModel
            {
                Text = e.When ?? "",
                Order = e.Order,
                IsLoop = e.Style == EdgeStyle.Loop,
                Tooltip = $"{e.Order}. {e.When}\n→ {(e.To.Kind == NodeKind.End ? "end" : e.To.Id)}",
            };
        }

        return new BlueprintGraph { Layout = layout, Nodes = nodes, Labels = labels };
    }

    [RelayCommand]
    private void OpenScope(string? stageName)
    {
        var st = stageName is null ? null : Scope?.Find(stageName);
        if (st?.Nested is not { } nested) return;
        _host.Navigate(() =>
        {
            _scopePath = nested.Path;
            SelectedId = null;
            Refresh();
        });
    }

    [RelayCommand]
    private void NavigateTo(BreadcrumbItem? item)
    {
        if (item is null || item.IsLast) return;
        var child = Scope?.Ancestry().TakeWhile(s => s != item.Scope).LastOrDefault();
        _host.Navigate(() =>
        {
            _scopePath = item.Scope.Path;
            SelectedId = null;
            Refresh();
            if (child?.Owner is { } owner) SelectedId = owner.Name;
        });
    }

    [RelayCommand]
    private void GoUp()
    {
        if (Scope?.Parent is { } parent) NavigateTo(new BreadcrumbItem(parent.Title, parent, false));
    }

    [RelayCommand]
    private void AddStage()
    {
        var model = _host.Analysis?.Model;
        if (Scope is null || model?.Blueprint is null) return;
        var name = BlueprintEditor.NewStageName(model.Blueprint);
        var scope = Scope;
        if (_host.EditFactory(t => BlueprintEditor.AddStage(t, scope, name), $"Added stage '{name}'"))
        {
            SelectedId = name;
        }
    }

    [RelayCommand]
    private void CreateBlueprint()
    {
        var model = _host.Analysis?.Model;
        if (model is null) return;
        var foreman = model.Foreman?.Name ?? "foreman";
        var blueprint = new List<KeyValuePair<string, object>>
        {
            new("worker", foreman),
            new("start", new List<KeyValuePair<string, object>> { new("to", "triage") }),
            new("stages", new List<KeyValuePair<string, object>>
            {
                new("triage", new List<KeyValuePair<string, object>>
                {
                    new("worker", foreman),
                    new("prompt", "Assess the incoming request and decide how to proceed."),
                    new("to", "end"),
                }),
            }),
        };
        _host.EditFactory(t => YamlEditor.AddEntry(t, [], "blueprint", blueprint), "Added a blueprint");
    }

    // ---- editing on the canvas -----------------------------------------------------------------------------------

    /// <summary>Asks the canvas to open the title of a stage for typing (after it is drawn).</summary>
    public event Action<string>? RenameRequested;

    /// <summary>Asks the canvas to open the condition of a new transition for typing.</summary>
    public event Action<string, string>? ConditionRequested;

    /// <summary>Workers a stage can be given, for the worker menu on a stage.</summary>
    public IReadOnlyList<string> WorkerNames => _host.Analysis?.Model.Workers.Keys.ToList() ?? [];

    private BlueprintStage? StageFor(string? id) => id is null or LayoutNode.StartId or LayoutNode.EndId ? null : Scope?.Find(id);

    /// <summary>
    /// The + under a stage (or under Start): adds a stage right after it. When the stage simply goes on to one next
    /// step, the new stage is put in between; otherwise it becomes one more possible next step.
    /// </summary>
    public void AddStageAfter(string fromId)
    {
        var model = _host.Analysis?.Model;
        if (Scope is not { } scope || model?.Blueprint is null) return;
        var from = StageFor(fromId);
        if (fromId != LayoutNode.StartId && from is null) return;
        var name = BlueprintEditor.NewStageName(model.Blueprint);
        var edges = from?.Edges ?? scope.StartEdges;
        var insert = edges is [{ IsConditional: false }];
        var edited = _host.EditFactory(t =>
        {
            if (insert)
            {
                t = BlueprintEditor.AddStage(t, scope, name, to: edges[0].Target);
                return BlueprintEditor.SetEdge(t, scope, from, 0, name, null);
            }

            t = BlueprintEditor.AddStage(t, scope, name);
            return BlueprintEditor.AddEdge(t, scope, from, name);
        }, $"Added stage '{name}'. Type its name, then press Enter.");
        if (!edited) return;
        SelectedId = name;
        RenameRequested?.Invoke(name);
    }

    /// <summary>Dragging from the + of one stage onto another: adds a transition between them.</summary>
    public void Connect(string fromId, string toId)
    {
        if (Scope is not { } scope || fromId == toId || toId == LayoutNode.StartId) return;
        var from = StageFor(fromId);
        if (fromId != LayoutNode.StartId && from is null) return;
        var target = toId == LayoutNode.EndId ? "end" : toId;
        var edges = from?.Edges ?? scope.StartEdges;
        if (edges.Any(e => e.Target == target))
        {
            _host.ShowMessage($"{(from?.Title ?? "Start")} already leads to {(target == "end" ? "End" : StageFor(target)?.Title ?? target)}.");
            return;
        }

        // A stage that only went to End now goes to the new target instead.
        var replace = edges is [{ IsConditional: false, Target: "end" }];
        var description = $"Connected {(from?.Title ?? "Start")} to {(target == "end" ? "End" : StageFor(target)?.Title ?? target)}";
        var edited = _host.EditFactory(
            t => replace ? BlueprintEditor.SetEdge(t, scope, from, 0, target, null) : BlueprintEditor.AddEdge(t, scope, from, target),
            replace ? description + "." : description + ". Type when this path is taken, then press Enter.");
        if (!edited) return;
        SelectedId = fromId;
        if (!replace && edges.Count > 0) ConditionRequested?.Invoke(fromId, toId);
    }

    /// <summary>Sets the name shown on a stage (its displayName; the stage key stays, so links to it keep working).</summary>
    public void RenameStage(string id, string title)
    {
        if (StageFor(id) is not { } st) return;
        title = title.Trim();
        if (title.Length == 0 || title == st.Title) return;
        var value = title == BlueprintStage.Humanize(st.Name) ? null : title;
        _host.EditFactory(t => BlueprintEditor.SetStageField(t, st, "displayName", value), $"Renamed '{st.Name}' to '{title}'");
    }

    public void SetStageWorker(string id, string worker)
    {
        if (StageFor(id) is not { } st || st.Worker == worker) return;
        _host.EditFactory(t => BlueprintEditor.SetStageField(t, st, "worker", worker), $"'{st.Title}' is now done by {worker}");
    }

    public void DeleteStage(string id)
    {
        if (StageFor(id) is not { } st) return;
        if (_host.EditFactory(t => BlueprintEditor.DeleteStage(t, st), $"Deleted stage '{st.Title}'. Press Ctrl+Z to undo.")) SelectedId = null;
    }

    /// <summary>Sets the condition of a transition from its label on the canvas.</summary>
    public void SetCondition(LayoutEdge edge, string when)
    {
        if (Scope is not { } scope || edge.Edge is not { } e) return;
        var from = StageFor(edge.From.Id);
        if (edge.From.Id != LayoutNode.StartId && from is null) return;
        when = when.Trim();
        if (when.Length == 0 || when == e.When) return;
        _host.EditFactory(t => BlueprintEditor.SetEdge(t, scope, from, e.Index, e.Target, when), "Updated the condition");
    }

    /// <summary>Called after a rename so the selection follows the stage.</summary>
    public void Select(string? id) => SelectedId = id;

    public void ResetScope() => ShowScope(null);

    /// <summary>Shows a level of the diagram on the next refresh (the top level when null).</summary>
    public void ShowScope(object[]? path)
    {
        _scopePath = path ?? ["blueprint"];
        SelectedId = null;
    }
}
