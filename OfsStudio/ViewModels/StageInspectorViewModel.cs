using System.Collections.ObjectModel;
using Ofs.Core;
using Ofs.Core.Editing;
using Ofs.Core.Model;

namespace OfsStudio.ViewModels;

public enum InspectorMode
{
    None,
    Scope,
    Start,
    Stage,

    /// <summary>An automation's tag above the chart.</summary>
    Automation,
}

/// <summary>Right-hand panel of the blueprint view: edits the selected stage (or scope) in factory.yaml.</summary>
[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class StageInspectorViewModel : ObservableObject
{
    private readonly IStudioHost _host;
    private readonly BlueprintViewModel _owner;
    private bool _refreshing;

    public StageInspectorViewModel(IStudioHost host, BlueprintViewModel owner)
    {
        _host = host;
        _owner = owner;
    }

    public BlueprintScope? Scope { get; private set; }

    public BlueprintStage? Stage { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsScope), nameof(IsStart), nameof(IsStage), nameof(IsEmpty), nameof(HasTransitions), nameof(IsLeaf), nameof(IsAutomation))]
    private InspectorMode _mode;

    public bool IsEmpty => Mode == InspectorMode.None;

    public bool IsScope => Mode == InspectorMode.Scope;

    public bool IsStart => Mode == InspectorMode.Start;

    public bool IsStage => Mode == InspectorMode.Stage;

    public bool IsAutomation => Mode == InspectorMode.Automation;

    /// <summary>The automation shown, when an automation's tag is selected.</summary>
    public AutomationEntry? Automation { get; private set; }

    /// <summary>What starts the automation: "Slack: app mention".</summary>
    public ObservableCollection<string> Triggers { get; } = [];

    /// <summary>The automation's instructions to the worker.</summary>
    [ObservableProperty]
    private string? _instructions;

    public bool HasInstructions => !string.IsNullOrWhiteSpace(Instructions);

    [RelayCommand]
    private void OpenAutomation()
    {
        if (Automation is { } a) _host.OpenFile(a.Path);
    }

    public bool IsLeaf => IsStage && Stage?.Kind == StageKind.Leaf;

    public bool IsNestedScope => IsStage && Stage?.Nested is not null;

    /// <summary>The level shown comes from a shared blueprint, so it is read-only here.</summary>
    public bool IsBorrowed => Mode is InspectorMode.Scope or InspectorMode.Start or InspectorMode.Stage && Scope?.IsBorrowed == true;

    public bool IsEditable => !IsBorrowed;

    /// <summary>What to do next in the workflow view: edit, or (for borrowed stages) just look.</summary>
    public string ScopeHint => IsBorrowed
        ? "Select a stage on the canvas to see what it does."
        : "Select a stage on the canvas to edit it, or the Start node to change where work enters this workflow.";

    /// <summary>"Comes from uno/app-factory in Uno Platform factory components…"</summary>
    [ObservableProperty]
    private string _borrowedText = "";

    /// <summary>What this factory changes on the borrowed stage.</summary>
    public ObservableCollection<string> Changes { get; } = [];

    public bool HasChanges => Changes.Count > 0;

    public bool IsImported => IsStage && Stage?.Kind == StageKind.Imported;

    public bool HasTransitions => Mode is InspectorMode.Start or InspectorMode.Stage;

    [ObservableProperty]
    private string _heading = "";

    [ObservableProperty]
    private string _kindText = "";

    [ObservableProperty]
    private string _executionText = "";

    public ObservableCollection<string> Workers { get; } = [];

    public ObservableCollection<string> Targets { get; } = [];

    public ObservableCollection<EdgeRowViewModel> Edges { get; } = [];

    public ObservableCollection<GateRowViewModel> Gates { get; } = [];

    public ObservableCollection<ProblemItem> Problems { get; } = [];

    public ObservableCollection<SettingRow> WorkerSettings { get; } = [];

    public bool HasProblems => Problems.Count > 0;

    public bool HasGates => Gates.Count > 0;

    public bool HasWorkerSettings => WorkerSettings.Count > 0;

    public bool CanDelete => IsStage && IsEditable && Scope?.Stages.Count > 1;

    [ObservableProperty]
    private string? _name;

    [ObservableProperty]
    private string? _displayName;

    [ObservableProperty]
    private string? _description;

    [ObservableProperty]
    private string? _worker;

    [ObservableProperty]
    private string? _inputs;

    [ObservableProperty]
    private string? _outputs;

    [ObservableProperty]
    private string? _prompt;

    [ObservableProperty]
    private string? _promptFile;

    public bool HasPromptFile => !string.IsNullOrEmpty(PromptFile);

    public bool HasInlinePrompt => IsLeaf && !HasPromptFile;

    [ObservableProperty]
    private string? _extends;

    [ObservableProperty]
    private string _scopeStats = "";

    /// <param name="scope">The level of the blueprint shown.</param>
    /// <param name="stageName">The selected stage, "start", or null for the level itself.</param>
    /// <param name="automation">The selected automation tag, if any.</param>
    public void Show(BlueprintScope? scope, string? stageName, AutomationEntry? automation = null)
    {
        _refreshing = true;
        try
        {
            Scope = scope;
            Automation = scope is null ? null : automation;
            Stage = automation is not null || stageName is null or "start" ? null : scope?.Find(stageName);
            Mode = scope is null ? InspectorMode.None
                : Automation is not null ? InspectorMode.Automation
                : stageName == "start" ? InspectorMode.Start
                : Stage is not null ? InspectorMode.Stage
                : InspectorMode.Scope;

            var model = _host.Analysis?.Model;
            Changes.Clear();
            BorrowedText = "";
            if (IsBorrowed && scope is not null)
            {
                var from = scope.Ancestry().FirstOrDefault(a => a.IsExpanded)?.Extends ?? scope.BorrowedFrom;
                var title = scope.BorrowedFrom is { } alias && model?.Shared.GetValueOrDefault(alias) is { } shared ? shared.Title : "a shared source";
                BorrowedText = Mode == InspectorMode.Stage
                    ? $"This stage comes from {from} in {title}, so it can't be edited here. This factory can pick who does it and adjust its gates in factory.yaml."
                    : $"These stages come from {from} in {title}, so they can't be edited here.";
                if (Mode == InspectorMode.Stage && scope.Find(stageName!) is { } bst)
                {
                    if (bst.SharedWorker is { } sw) Changes.Add($"Done by {bst.Worker}, this factory's worker based on {sw}");
                    foreach (var c in bst.Changes) Changes.Add(c);
                }
            }

            Workers.Clear();
            if (model is not null)
            {
                foreach (var w in model.Workers.Keys) Workers.Add(w);
            }

            Targets.Clear();
            if (scope is not null)
            {
                foreach (var s in scope.Stages) Targets.Add(s.Name);
                Targets.Add("end");
            }

            var st = Stage;
            Name = st?.Name;
            DisplayName = st?.DisplayName;
            Description = st?.Description;
            Inputs = st?.Inputs;
            Outputs = st?.Outputs;
            Prompt = st?.PromptText;
            PromptFile = st?.PromptFile;
            Extends = st?.Extends;
            var worker = Mode == InspectorMode.Stage ? st?.Worker : scope?.Worker;
            if (worker is not null && !Workers.Contains(worker)) Workers.Add(worker);
            Worker = worker;

            Heading = Mode switch
            {
                InspectorMode.Scope => scope!.Owner is null ? "Blueprint" : scope.Title,
                InspectorMode.Start => "Start",
                InspectorMode.Stage => st!.Title,
                InspectorMode.Automation => Automation!.Title,
                _ => "",
            };
            KindText = Mode switch
            {
                InspectorMode.Scope => scope!.Owner is null ? "WORKFLOW" : "SUB-WORKFLOW",
                InspectorMode.Start => "ENTRY POINT",
                InspectorMode.Stage => (st!.Kind switch { StageKind.Scope => "STAGE WITH A SUB-WORKFLOW", StageKind.Imported => "BORROWED STAGES", _ => "STAGE" })
                    + (st.IsBorrowed ? " · BORROWED" : ""),
                InspectorMode.Automation => "AUTOMATION",
                _ => "",
            };
            ExecutionText = Mode switch
            {
                InspectorMode.Scope => $"Led by {scope!.Worker ?? "?"}. Stages given to another worker run as separate child runs; stages given to {scope.Worker ?? "the lead worker"} run inline in its own session.",
                InspectorMode.Start => "Transitions are evaluated in order; the first matching condition wins.",
                InspectorMode.Stage when st!.Kind == StageKind.Scope => $"Contains its own stages, led by {st.Nested?.Worker ?? "?"}. Double-click it on the canvas to open them.",
                InspectorMode.Stage when st!.Kind == StageKind.Imported && st.Nested is not null =>
                    $"Runs the stages of {st.Extends}, led by {st.Nested.Worker ?? "?"}. Double-click it on the canvas to see them.",
                InspectorMode.Stage when st!.Kind == StageKind.Imported => "Imported from a shared component; its stages are resolved at run time.",
                InspectorMode.Stage when st!.RunsInline => $"Runs inline in the {scope!.Worker} session.",
                InspectorMode.Stage => $"Dispatched by {scope!.Worker ?? "the lead worker"} as a child run of {st!.Worker ?? "?"}.",
                InspectorMode.Automation => AutomationText(scope!, Automation!),
                _ => "",
            };

            var stages = scope?.Stages.Count ?? 0;
            var gates = scope?.Stages.Sum(s => s.Gates.Count) ?? 0;
            ScopeStats = $"{stages} {(stages == 1 ? "stage" : "stages")} · {gates} {(gates == 1 ? "gate" : "gates")}";

            Triggers.Clear();
            foreach (var t in Automation?.Model.Triggers ?? []) Triggers.Add(AutomationEntry.TriggerText(t));
            // Markdown wraps lines by hand; join them so the text reflows in the panel.
            Instructions = Automation?.Model.Body is { } body
                ? System.Text.RegularExpressions.Regex.Replace(body.Trim().Replace("\r\n", "\n"), @"(?<!\n)\n(?!\n)", " ")
                : null;

            RebuildEdges();
            RebuildGates();
            RebuildProblems();
            RebuildWorkerSettings(model, Mode switch
            {
                InspectorMode.Stage => st?.Worker,
                InspectorMode.Automation => null,
                _ => scope?.Worker,
            });

            foreach (var p in new[]
                     {
                         nameof(IsLeaf), nameof(IsNestedScope), nameof(IsImported), nameof(CanDelete), nameof(HasPromptFile),
                         nameof(IsBorrowed), nameof(IsEditable), nameof(HasChanges), nameof(ScopeHint),
                         nameof(HasInlinePrompt), nameof(HasGates), nameof(HasProblems), nameof(HasWorkerSettings), nameof(HasTransitions),
                         nameof(HasInstructions),
                     })
            {
                OnPropertyChanged(p);
            }
        }
        finally
        {
            _refreshing = false;
        }
    }

    private static string AutomationText(BlueprintScope scope, AutomationEntry a)
    {
        var text = a.StartsText(scope) + (a.Stage is null ? $", handing it to {scope.Worker ?? "the foreman"}." : ", skipping the stages before it.");
        return a.Enabled ? text : text + " It is turned off, so it does not run.";
    }

    private void RebuildEdges()
    {
        Edges.Clear();
        if (Scope is null || !HasTransitions) return;
        var edges = Mode == InspectorMode.Start ? Scope.StartEdges : Stage!.Edges;
        var conditional = edges.All(e => e.IsConditional) && edges.Count > 0;
        for (var i = 0; i < edges.Count; i++)
        {
            Edges.Add(new EdgeRowViewModel(this, i, edges[i], Targets, i > 0 && conditional, i < edges.Count - 1 && conditional, edges.Count));
        }
    }

    private void RebuildGates()
    {
        Gates.Clear();
        if (Stage is null || Mode != InspectorMode.Stage) return;
        foreach (var g in Stage.Gates) Gates.Add(new GateRowViewModel(this, g));
    }

    private void RebuildProblems()
    {
        Problems.Clear();
        var analysis = _host.Analysis;
        if (analysis is null || Scope is null) return;
        if (Mode == InspectorMode.Automation)
        {
            foreach (var d in analysis.For(Automation!.Path)) Problems.Add(new ProblemItem(d));
            return;
        }

        var diagnostics = Scope.IsBorrowed ? analysis.For(Scope.File).Concat(analysis.For("factory.yaml")) : analysis.For("factory.yaml");
        foreach (var d in diagnostics)
        {
            var hit = Mode == InspectorMode.Stage ? DiagnosticMatch.Stage(d, Stage!.Name)
                : Mode == InspectorMode.Start ? d.Message.Contains("start", StringComparison.Ordinal) && DiagnosticMatch.InScope(d, Scope)
                : DiagnosticMatch.InScope(d, Scope);
            if (hit) Problems.Add(new ProblemItem(d));
        }
    }

    private void RebuildWorkerSettings(FactoryModel? model, string? worker)
    {
        WorkerSettings.Clear();
        if (model is null || model.FindWorker(worker) is not { } w) return;
        foreach (var s in EffectiveSettings.ForWorker(model, w))
        {
            WorkerSettings.Add(new SettingRow(s.Setting, s.Value, s.Source, s.IsOverride));
        }
    }

    private void Edit(Func<string, string> edit, string what)
    {
        if (_refreshing || IsBorrowed) return;
        _host.EditFactory(edit, what);
    }

    partial void OnNameChanged(string? value)
    {
        if (_refreshing || IsBorrowed || Stage is not { } st || string.IsNullOrWhiteSpace(value) || value == st.Name) return;
        var newName = value.Trim();
        if (_host.EditFactory(t => BlueprintEditor.RenameStage(t, st, newName), $"Renamed '{st.Name}' to '{newName}'"))
        {
            _owner.Select(newName);
        }
        else
        {
            _refreshing = true;
            Name = st.Name;
            _refreshing = false;
        }
    }

    partial void OnDisplayNameChanged(string? value) => SetField("displayName", value, Stage?.DisplayName);

    partial void OnDescriptionChanged(string? value) => SetField("description", value, Stage?.Description);

    partial void OnInputsChanged(string? value) => SetField("inputs", value, Stage?.Inputs);

    partial void OnOutputsChanged(string? value) => SetField("outputs", value, Stage?.Outputs);

    partial void OnPromptChanged(string? value) => SetField("prompt", value, Stage?.PromptText);

    partial void OnWorkerChanged(string? value)
    {
        if (_refreshing || string.IsNullOrEmpty(value) || Scope is not { } scope) return;
        if (Mode == InspectorMode.Stage && Stage is { } st && value != st.Worker)
        {
            Edit(t => BlueprintEditor.SetStageField(t, st, "worker", value), $"Staffed '{st.Name}' with {value}");
        }
        else if (Mode == InspectorMode.Scope && value != scope.Worker)
        {
            Edit(t => BlueprintEditor.SetScopeWorker(t, scope, value), $"Lead worker set to {value}");
        }
    }

    private void SetField(string field, string? value, string? current)
    {
        if (_refreshing || Stage is not { } st) return;
        var normalized = BlueprintEditor.NormalizeText(value)?.TrimEnd('\n');
        if ((normalized ?? "") == (current?.TrimEnd('\n') ?? "")) return;
        Edit(t => BlueprintEditor.SetStageField(t, st, field, value), $"Updated {field} of '{st.Name}'");
    }

    internal void SetEdge(int index, string target, string? when)
    {
        if (Scope is not { } scope) return;
        var stage = Mode == InspectorMode.Stage ? Stage : null;
        Edit(t => BlueprintEditor.SetEdge(t, scope, stage, index, target, when), "Updated transition");
    }

    internal void RemoveEdge(int index)
    {
        if (Scope is not { } scope) return;
        var stage = Mode == InspectorMode.Stage ? Stage : null;
        Edit(t => BlueprintEditor.RemoveEdge(t, scope, stage, index), "Removed transition");
    }

    internal void MoveEdge(int index, int delta)
    {
        if (Scope is not { } scope) return;
        var stage = Mode == InspectorMode.Stage ? Stage : null;
        Edit(t => BlueprintEditor.MoveEdge(t, scope, stage, index, delta), "Reordered transitions");
    }

    internal void SetGate(string gate, string field, string? value)
    {
        if (Stage is not { } st) return;
        Edit(t => BlueprintEditor.SetGateField(t, st, gate, field, value), $"Updated gate '{gate}'");
    }

    internal void RemoveGate(string gate)
    {
        if (Stage is not { } st) return;
        Edit(t => BlueprintEditor.RemoveGate(t, st, gate), $"Removed gate '{gate}'");
    }

    [RelayCommand]
    private void AddTransition()
    {
        if (Scope is not { } scope) return;
        var stage = Mode == InspectorMode.Stage ? Stage : null;
        var target = "end";
        Edit(t => BlueprintEditor.AddEdge(t, scope, stage, target), "Added transition");
    }

    [RelayCommand]
    private void AddGate()
    {
        if (Stage is not { } st) return;
        var name = "review";
        for (var i = 2; st.Gates.Any(g => g.Name == name); i++) name = $"review_{i}";
        Edit(t => BlueprintEditor.AddGate(t, st, name), $"Added gate '{name}'");
    }

    [RelayCommand]
    private void DeleteStage()
    {
        if (Stage is not { } st || IsBorrowed) return;
        if (_host.EditFactory(t => BlueprintEditor.DeleteStage(t, st), $"Deleted stage '{st.Name}'"))
        {
            _owner.Select(null);
        }
    }

    [RelayCommand]
    private void OpenPromptFile()
    {
        if (PromptFile is { } pf) _host.OpenFile(pf);
    }

    [RelayCommand]
    private void OpenScope()
    {
        if (Stage?.Nested is not null) _owner.OpenScopeCommand.Execute(Stage.Name);
    }

    [RelayCommand]
    private void ShowInYaml()
    {
        var line = Mode switch
        {
            InspectorMode.Stage => Stage?.Line ?? 0,
            InspectorMode.Start => Scope?.StartLine ?? 0,
            _ => 0,
        };
        _host.OpenFile(Scope?.File ?? "factory.yaml", line);
    }

    [RelayCommand]
    private void OpenWorker()
    {
        if (_host.Analysis?.Model.FindWorker(Worker) is { } wm) _host.OpenFile(wm.Path);
    }
}

[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class EdgeRowViewModel : ObservableObject
{
    private readonly StageInspectorViewModel _owner;
    private readonly BlueprintEdge _edge;
    private readonly bool _ready;

    public EdgeRowViewModel(StageInspectorViewModel owner, int index, BlueprintEdge edge, IReadOnlyList<string> targets, bool canMoveUp, bool canMoveDown, int count)
    {
        _owner = owner;
        _edge = edge;
        Index = index;
        Targets = targets.Contains(edge.Target) ? targets : [.. targets, edge.Target];
        _target = edge.Target;
        _when = edge.When;
        CanMoveUp = canMoveUp;
        CanMoveDown = canMoveDown;
        IsConditional = edge.IsConditional;
        IsOnly = count == 1;
        _ready = true;
    }

    public int Index { get; }

    public string OrderText => (Index + 1).ToString();

    public IReadOnlyList<string> Targets { get; }

    public bool CanMoveUp { get; }

    public bool CanMoveDown { get; }

    public bool IsConditional { get; }

    public bool IsOnly { get; }

    public string WhenPlaceholder => IsOnly && !IsConditional ? "Always (no condition)" : "When…";

    [ObservableProperty]
    private string _target;

    [ObservableProperty]
    private string? _when;

    partial void OnTargetChanged(string value)
    {
        if (_ready && !string.IsNullOrEmpty(value) && value != _edge.Target) _owner.SetEdge(Index, value, When);
    }

    partial void OnWhenChanged(string? value)
    {
        if (!_ready) return;
        var now = BlueprintEditor.NormalizeText(value)?.TrimEnd('\n') ?? "";
        if (now == (_edge.When?.TrimEnd('\n') ?? "")) return;
        _owner.SetEdge(Index, Target, value);
    }

    [RelayCommand]
    private void Remove() => _owner.RemoveEdge(Index);

    [RelayCommand]
    private void MoveUp() => _owner.MoveEdge(Index, -1);

    [RelayCommand]
    private void MoveDown() => _owner.MoveEdge(Index, 1);
}

[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class GateRowViewModel : ObservableObject
{
    private readonly StageInspectorViewModel _owner;
    private readonly BlueprintGate _gate;
    private readonly bool _ready;

    public GateRowViewModel(StageInspectorViewModel owner, BlueprintGate gate)
    {
        _owner = owner;
        _gate = gate;
        Name = gate.Name;
        _when = gate.When;
        _prompt = gate.Prompt;
        _outputs = gate.Outputs;
        _ready = true;
    }

    public string Name { get; }

    public string Title => BlueprintStage.Humanize(Name);

    [ObservableProperty]
    private string? _when;

    [ObservableProperty]
    private string? _prompt;

    [ObservableProperty]
    private string? _outputs;

    partial void OnWhenChanged(string? value) => Set("when", value, _gate.When);

    partial void OnPromptChanged(string? value) => Set("prompt", value, _gate.Prompt);

    partial void OnOutputsChanged(string? value) => Set("outputs", value, _gate.Outputs);

    private void Set(string field, string? value, string? current)
    {
        if (!_ready) return;
        if ((BlueprintEditor.NormalizeText(value)?.TrimEnd('\n') ?? "") == (current?.TrimEnd('\n') ?? "")) return;
        _owner.SetGate(Name, field, value);
    }

    [RelayCommand]
    private void Remove() => _owner.RemoveGate(Name);
}

/// <summary>Heuristics that attach factory.yaml diagnostics to blueprint elements.</summary>
public static class DiagnosticMatch
{
    public static bool Stage(Diagnostic d, string name) =>
        d.Message.Contains($"'{name}'", StringComparison.Ordinal) || ContainsPathSegment(d.Message, $"stages.{name}");

    public static bool InScope(Diagnostic d, BlueprintScope scope) =>
        scope.Owner is null
            ? d.Message.StartsWith("blueprint", StringComparison.Ordinal) || d.Code.StartsWith("stage", StringComparison.Ordinal)
              || d.Code is "start-end" or "edge-target" or "end-unreachable" or "blueprint-root" or "containment-cycle"
            : Stage(d, scope.Owner.Name) || scope.Stages.Any(s => Stage(d, s.Name));

    private static bool ContainsPathSegment(string message, string segment)
    {
        var i = message.IndexOf(segment, StringComparison.Ordinal);
        while (i >= 0)
        {
            var end = i + segment.Length;
            if (end >= message.Length || message[end] is '.' or ':' or '[' or ' ') return true;
            i = message.IndexOf(segment, end, StringComparison.Ordinal);
        }

        return false;
    }
}
