using Ofs.Core.Model;
using Ofs.Core.Workspace;
using Ofs.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace Ofs.Core.Compare;

public enum ChangeKind
{
    Added,
    Removed,
    Changed,
}

/// <summary>One setting or field that differs. Null means "not set" on that side.</summary>
public sealed record FieldChange(string Field, string? Before, string? After)
{
    /// <summary>The change without the field name: "a → b", "set to b", "removed (was a)" or "changed".</summary>
    public string ValueSummary => (Before, After) switch
    {
        (null, _) => $"set to {Short(After)}",
        (_, null) => $"removed (was {Short(Before)})",
        _ when Before!.Contains('\n') || After!.Contains('\n') || Before.Length + After!.Length > 90 => "changed",
        _ => $"{Short(Before)} → {Short(After)}",
    };

    public string Summary => ValueSummary == "changed" ? $"{Field} changed" : $"{Field}: {ValueSummary}";

    internal static string Short(string? text, int max = 48)
    {
        if (text is null) return "nothing";
        var one = string.Join(' ', text.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return one.Length <= max ? one : one[..(max - 1)] + "…";
    }
}

/// <summary>A stage that was added, removed, or whose fields (or sub-workflow) changed.</summary>
public sealed class StageChange(string name, ChangeKind kind, BlueprintStage? before, BlueprintStage? after)
{
    public string Name { get; } = name;

    public ChangeKind Kind { get; internal set; } = kind;

    public BlueprintStage? Before { get; } = before;

    public BlueprintStage? After { get; } = after;

    public string Title => (After ?? Before)!.Title;

    public List<FieldChange> Fields { get; } = [];

    /// <summary>Changes inside this stage's sub-workflow.</summary>
    public int InsideCount { get; internal set; }
}

/// <summary>
/// Something a stage depends on that changed although the stage itself did not: its worker, that worker's skills or
/// runner, its prompt file, or an automation that starts it.
/// </summary>
/// <param name="Kind">Worker, Skill, Runner, Prompt or Automation.</param>
/// <param name="Text">What changed, in words: "Worker implementer changed".</param>
/// <param name="FilePath">The file to show the text changes of.</param>
public sealed record RelatedChange(string Kind, string Text, string FilePath);

/// <summary>A transition, from a stage name (or <see cref="FactoryComparison.StartKey"/>) to a target.</summary>
/// <param name="Edge">The transition in the merged scope (the instance the diagram is drawn from).</param>
public sealed record EdgeChange(string From, string Target, ChangeKind Kind, string? WhenBefore, string? WhenAfter, BlueprintEdge Edge);

/// <summary>
/// One level of the blueprint in both versions, merged into a single scope that can be laid out: stages of the
/// newer version in order, removed stages slotted back where they were, and transitions from both.
/// </summary>
public sealed class ScopeComparison
{
    private readonly Dictionary<string, StageChange> _stages = new(StringComparer.Ordinal);
    private readonly List<EdgeChange> _edges = [];
    private readonly Dictionary<BlueprintEdge, EdgeChange> _byEdge = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, List<RelatedChange>> _related = new(StringComparer.Ordinal);

    internal ScopeComparison(BlueprintScope merged, BlueprintScope? before, BlueprintScope? after, ScopeComparison? parent)
    {
        Merged = merged;
        Before = before;
        After = after;
        Parent = parent;
    }

    public BlueprintScope Merged { get; }

    public BlueprintScope? Before { get; }

    public BlueprintScope? After { get; }

    public ScopeComparison? Parent { get; }

    public object[] Path => Merged.Path;

    public string Title => Merged.Title;

    public FieldChange? LeadWorker { get; internal set; }

    public IReadOnlyDictionary<string, StageChange> Stages => _stages;

    public IReadOnlyList<EdgeChange> Edges => _edges;

    public List<ScopeComparison> Children { get; } = [];

    /// <summary>Changes on this level and below (stages, transitions, lead worker).</summary>
    public int ChangeCount => _stages.Values.Count(s => s.Fields.Count > 0 || s.Kind != ChangeKind.Changed)
        + _edges.Count(e => !IsImplied(e)) + (LeadWorker is null ? 0 : 1) + Children.Sum(c => c.ChangeCount);

    public StageChange? StageState(string name) => _stages.GetValueOrDefault(name);

    /// <summary>
    /// What a stage (or <see cref="FactoryComparison.StartKey"/>, for the worker that leads this level) depends on
    /// and was changed: empty when nothing it uses changed.
    /// </summary>
    public IReadOnlyList<RelatedChange> Related(string stage) => _related.TryGetValue(stage, out var list) ? list : [];

    /// <summary>The stages (and Start) with related changes.</summary>
    public IEnumerable<string> WithRelated => _related.Keys;

    /// <summary>The first change between two stages (there can be several transitions with different conditions).</summary>
    public EdgeChange? EdgeState(string from, string target) => _edges.FirstOrDefault(e => e.From == from && e.Target == target);

    /// <summary>The change of a transition of <see cref="Merged"/>, null when it is the same in both versions.</summary>
    public EdgeChange? EdgeState(BlueprintEdge mergedEdge) => _byEdge.GetValueOrDefault(mergedEdge);

    /// <summary>
    /// Transitions of added or removed stages: implied by the stage itself. So is the way in from Start when
    /// the whole level is new or gone.
    /// </summary>
    public bool IsImplied(EdgeChange e) => e.From == FactoryComparison.StartKey
        ? Before is null || After is null
        : _stages.TryGetValue(e.From, out var s) && s.Kind != ChangeKind.Changed;

    internal void Add(StageChange change) => _stages[change.Name] = change;

    internal void Add(string stage, RelatedChange change)
    {
        if (!_related.TryGetValue(stage, out var list)) _related[stage] = list = [];
        if (!list.Contains(change)) list.Add(change);
    }

    internal void Add(EdgeChange change)
    {
        _edges.Add(change);
        _byEdge[change.Edge] = change;
    }

    public IEnumerable<ScopeComparison> All()
    {
        yield return this;
        foreach (var c in Children)
        {
            foreach (var d in c.All()) yield return d;
        }
    }
}

/// <summary>A line in the list of changes.</summary>
public sealed record ChangeItem(string Group, ChangeKind Kind, string Title, string? Detail = null)
{
    /// <summary>The blueprint level the change is on (to show it on the diagram).</summary>
    public object[]? ScopePath { get; init; }

    /// <summary>The stage the change is on or starts from (null for Start).</summary>
    public string? Stage { get; init; }

    /// <summary>The file to show the text changes of.</summary>
    public string? FilePath { get; init; }
}

public sealed record FileChange(string Path, ChangeKind Kind, FileKind FileKind, string? Before, string? After);

/// <summary>What differs between two versions of a factory: the blueprint, every resource, settings and files.</summary>
public sealed class FactoryComparison
{
    public const string StartKey = "start";

    private static readonly string[] s_groups = ["Blueprint", "Workers", "Automations", "Runners", "Scorers", "Webhooks", "Skills", "Benchmarks", "Imports", "Settings", "Other files"];

    private FactoryComparison(FactoryModel before, FactoryModel after)
    {
        Before = before;
        After = after;
    }

    public FactoryModel Before { get; }

    public FactoryModel After { get; }

    /// <summary>The blueprint's top level, merged; null when neither version has an inline blueprint.</summary>
    public ScopeComparison? Blueprint { get; private set; }

    public List<FileChange> Files { get; } = [];

    /// <summary>Shared skills (<c>skills/**</c>) that changed: every worker can use them, so no single stage is marked.</summary>
    public List<RelatedChange> SharedSkills { get; } = [];

    public List<ChangeItem> Items { get; } = [];

    public bool IsEmpty => Files.Count == 0;

    public ScopeComparison? Scope(object[]? path) =>
        path is null ? Blueprint : Blueprint?.All().FirstOrDefault(s => s.Path.SequenceEqual(path));

    public FileChange? File(string path) => Files.FirstOrDefault(f => f.Path == path);

    public static FactoryComparison Compare(FactoryModel before, FactoryModel after)
    {
        var c = new FactoryComparison(before, after);
        c.CompareFiles();
        c.CompareBlueprint();
        c.CompareResources();
        c.CompareSettings();
        c.AddOtherFiles();
        c.FindRelated();
        var order = s_groups.Select((g, i) => (g, i)).ToDictionary(x => x.g, x => x.i);
        var sorted = c.Items.Select((item, i) => (item, i)).OrderBy(x => order.GetValueOrDefault(x.item.Group, 99)).ThenBy(x => x.i).Select(x => x.item).ToList();
        c.Items.Clear();
        c.Items.AddRange(sorted);
        return c;
    }

    // ---- files ------------------------------------------------------------------------------------------------

    private void CompareFiles()
    {
        var a = Before.Workspace.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        var b = After.Workspace.Files.ToDictionary(f => f.Path, StringComparer.Ordinal);
        foreach (var path in a.Keys.Union(b.Keys).OrderBy(p => p, StringComparer.Ordinal))
        {
            a.TryGetValue(path, out var old);
            b.TryGetValue(path, out var @new);
            if (old is null) Files.Add(new FileChange(path, ChangeKind.Added, @new!.Kind, null, @new.Text));
            else if (@new is null) Files.Add(new FileChange(path, ChangeKind.Removed, old.Kind, old.Text, null));
            else if (old.Text != @new.Text) Files.Add(new FileChange(path, ChangeKind.Changed, @new.Kind, old.Text, @new.Text));
        }
    }

    private void AddOtherFiles()
    {
        var covered = Items.Select(i => i.FilePath).OfType<string>().ToHashSet(StringComparer.Ordinal);
        foreach (var f in Files.Where(f => !covered.Contains(f.Path)))
        {
            var verb = f.Kind switch { ChangeKind.Added => "Added", ChangeKind.Removed => "Removed", _ => "Changed" };
            Items.Add(new ChangeItem("Other files", f.Kind, $"{verb} {f.Path}") { FilePath = f.Path });
        }
    }

    // ---- blueprint ----------------------------------------------------------------------------------------------

    private void CompareBlueprint()
    {
        var a = Before.Blueprint;
        var b = After.Blueprint;
        if (a is null && b is null) return;
        if (a is null || b is null)
        {
            Items.Add(new ChangeItem("Blueprint", b is null ? ChangeKind.Removed : ChangeKind.Added,
                b is null ? "Removed the blueprint" : "Added a blueprint",
                b is null ? "The foreman decides how work gets done." : $"{b.AllStages().Count()} stages") { FilePath = "factory.yaml", ScopePath = ["blueprint"] });
        }

        // A blueprint taken from a shared component (extends) has no stages here; compare its settings instead.
        if (a?.Root.Extends is not null || b?.Root.Extends is not null)
        {
            var fields = new List<FieldChange>();
            Diff(Before.Root.Get("blueprint"), After.Root.Get("blueprint"), "", fields, ["stages", "start"]);
            foreach (var f in fields)
            {
                Items.Add(new ChangeItem("Blueprint", ChangeKind.Changed, $"Shared blueprint: {f.Field}", f.Summary) { FilePath = "factory.yaml" });
            }

            if ((a?.Root.Extends is null) == (b?.Root.Extends is null)) return;
        }

        Blueprint = Merge(a?.Root, b?.Root, null, null);
        if (a is not null && b is not null) AddScopeItems(Blueprint);
    }

    private ScopeComparison Merge(BlueprintScope? before, BlueprintScope? after, BlueprintStage? owner, ScopeComparison? parent)
    {
        var source = after ?? before!;
        var merged = new BlueprintScope(owner, parent?.Merged, source.Path)
        {
            Worker = after?.Worker ?? before?.Worker,
            Extends = after?.Extends ?? before?.Extends,
            StartLine = source.StartLine,
        };
        var cmp = new ScopeComparison(merged, before, after, parent);
        if (before is not null && after is not null && before.Worker != after.Worker)
            cmp.LeadWorker = new FieldChange("Lead worker", before.Worker, after.Worker);

        // Stage order: the newer version's, with removed stages put back after the stage they followed.
        var names = (after?.Stages ?? []).Select(s => s.Name).ToList();
        if (before is not null)
        {
            string? previous = null;
            foreach (var st in before.Stages)
            {
                if (!names.Contains(st.Name))
                {
                    var at = previous is null ? 0 : names.IndexOf(previous) + 1;
                    names.Insert(at, st.Name);
                }

                previous = st.Name;
            }
        }

        MergeEdges(cmp, StartKey, before?.StartEdges, after?.StartEdges, merged.StartEdges, before is null);
        foreach (var name in names)
        {
            var b = before?.Find(name);
            var a = after?.Find(name);
            var src = a ?? b!;
            var stage = new BlueprintStage(name, merged, src.Path)
            {
                Kind = src.Kind,
                DisplayName = src.DisplayName,
                Description = src.Description,
                Worker = src.Worker,
                Inputs = src.Inputs,
                Outputs = src.Outputs,
                PromptText = src.PromptText,
                PromptFile = src.PromptFile,
                Extends = src.Extends,
                Line = src.Line,
                HasSimpleTo = src.HasSimpleTo,
            };
            stage.Gates.AddRange(src.Gates);
            merged.Stages.Add(stage);

            var kind = b is null ? ChangeKind.Added : a is null ? ChangeKind.Removed : ChangeKind.Changed;
            var change = new StageChange(name, kind, b, a);
            if (a is not null && b is not null) CompareStage(b, a, change.Fields);
            MergeEdges(cmp, name, b?.Edges, a?.Edges, stage.Edges, b is null);

            if (src.Kind == StageKind.Scope || a?.Nested is not null || b?.Nested is not null)
            {
                stage.Kind = StageKind.Scope;
                var child = Merge(b?.Nested, a?.Nested, stage, cmp);
                stage.Nested = child.Merged;
                cmp.Children.Add(child);
                if (kind == ChangeKind.Changed) change.InsideCount = child.ChangeCount;
            }

            if (kind != ChangeKind.Changed || change.Fields.Count > 0 || change.InsideCount > 0) cmp.Add(change);
        }

        return cmp;
    }

    /// <summary>
    /// Pairs the transitions of a stage in both versions. Several transitions can lead to the same stage (with
    /// different conditions): they are paired in the order they are written.
    /// </summary>
    private static void MergeEdges(ScopeComparison cmp, string from, List<BlueprintEdge>? before, List<BlueprintEdge>? after,
        List<BlueprintEdge> into, bool fromAdded)
    {
        before ??= [];
        after ??= [];
        var unpaired = before.ToList();
        foreach (var e in after)
        {
            into.Add(e);
            var old = fromAdded ? null : unpaired.FirstOrDefault(x => x.Target == e.Target);
            if (old is not null) unpaired.Remove(old);
            if (old is null) cmp.Add(new EdgeChange(from, e.Target, ChangeKind.Added, null, e.When, e));
            else if (Normalize(old.When) != Normalize(e.When)) cmp.Add(new EdgeChange(from, e.Target, ChangeKind.Changed, old.When, e.When, e));
        }

        var next = after.Count == 0 ? 0 : after.Max(e => e.Index) + 1;
        foreach (var e in unpaired)
        {
            var kept = e with { Index = next++ };
            into.Add(kept);
            cmp.Add(new EdgeChange(from, e.Target, ChangeKind.Removed, e.When, null, kept));
        }
    }

    private static void CompareStage(BlueprintStage b, BlueprintStage a, List<FieldChange> fields)
    {
        void Field(string label, string? x, string? y)
        {
            if (Normalize(x) != Normalize(y)) fields.Add(new FieldChange(label, x, y));
        }

        Field("Name", b.Title, a.Title);
        Field("Worker", b.Worker, a.Worker);
        Field("Description", b.Description, a.Description);
        Field("Inputs", b.Inputs, a.Inputs);
        Field("Outputs", b.Outputs, a.Outputs);
        Field("Prompt", b.PromptFile is { } bf ? $"file {bf}" : b.PromptText, a.PromptFile is { } af ? $"file {af}" : a.PromptText);
        Field("Shared component", b.Extends, a.Extends);
        Field("Type", KindText(b.Kind), KindText(a.Kind));
        foreach (var name in b.Gates.Select(g => g.Name).Union(a.Gates.Select(g => g.Name)))
        {
            var gb = b.Gates.FirstOrDefault(g => g.Name == name);
            var ga = a.Gates.FirstOrDefault(g => g.Name == name);
            Field($"Gate {BlueprintStage.Humanize(name)}", GateText(gb), GateText(ga));
        }
    }

    private static string? GateText(BlueprintGate? g) => g is null ? null : string.Join("\n", new[] { g.When, g.Prompt, g.Outputs }.Where(x => x is not null));

    private static string KindText(StageKind k) => k switch { StageKind.Scope => "sub-workflow", StageKind.Imported => "shared", _ => "stage" };

    private static string? Normalize(string? text) => text?.Replace("\r\n", "\n").Trim();

    private void AddScopeItems(ScopeComparison scope)
    {
        var prefix = string.Join(" › ", scope.Merged.Ancestry().Reverse().Skip(1).Select(s => s.Title));
        string Where(string title) => prefix.Length == 0 ? title : $"{prefix} › {title}";
        string StageTitle(string name) => name == "end" ? "End" : name == StartKey ? "Start" : scope.Merged.Find(name)?.Title ?? name;

        if (scope.LeadWorker is { } lead)
            Items.Add(new ChangeItem("Blueprint", ChangeKind.Changed, Where("Lead worker"), lead.Summary) { ScopePath = scope.Path, FilePath = "factory.yaml" });

        foreach (var st in scope.Merged.Stages)
        {
            if (scope.StageState(st.Name) is not { } change) continue;
            var (verb, detail) = change.Kind switch
            {
                ChangeKind.Added => ("Added stage", st.Worker is null ? null : $"done by {st.Worker}"),
                ChangeKind.Removed => ("Removed stage", null),
                _ => ("Changed stage", string.Join(" · ", change.Fields.Select(f => f.Summary).Take(3)
                    .Concat(change.Fields.Count > 3 ? [$"+{change.Fields.Count - 3} more"] : [])
                    .Concat(change.InsideCount > 0 ? [$"{change.InsideCount} change{(change.InsideCount == 1 ? "" : "s")} inside"] : []))),
            };
            // A stage whose only changes are inside its sub-workflow: those are listed on their own.
            if (change.Kind == ChangeKind.Changed && change.Fields.Count == 0) continue;
            Items.Add(new ChangeItem("Blueprint", change.Kind, $"{verb} {Where(change.Title)}", detail) { ScopePath = scope.Path, Stage = st.Name, FilePath = "factory.yaml" });
        }

        foreach (var e in scope.Edges)
        {
            if (scope.IsImplied(e)) continue;
            var arrow = $"{StageTitle(e.From)} → {StageTitle(e.Target)}";
            var (title, detail) = e.Kind switch
            {
                ChangeKind.Added => ($"New path {Where(arrow)}", e.WhenAfter is null ? "always" : $"when {FieldChange.Short(e.WhenAfter, 90)}"),
                ChangeKind.Removed => ($"Removed path {Where(arrow)}", e.WhenBefore is null ? null : $"was: when {FieldChange.Short(e.WhenBefore, 90)}"),
                _ => ($"Changed condition {Where(arrow)}", $"{FieldChange.Short(e.WhenBefore, 60)} → {FieldChange.Short(e.WhenAfter, 60)}"),
            };
            Items.Add(new ChangeItem("Blueprint", e.Kind, title, detail) { ScopePath = scope.Path, Stage = e.From == StartKey ? null : e.From, FilePath = "factory.yaml" });
        }

        foreach (var child in scope.Children)
        {
            var owner = scope.StageState(child.Merged.Owner!.Name);
            if (owner?.Kind is ChangeKind.Added or ChangeKind.Removed) continue;
            AddScopeItems(child);
        }
    }

    // ---- what stages depend on ---------------------------------------------------------------------------------

    /// <summary>
    /// Marks the stages whose worker, worker skills, runner, prompt file or starting automation changed, so a
    /// change made outside factory.yaml still shows where it lands on the blueprint.
    /// </summary>
    private void FindRelated()
    {
        var changed = Files.ToDictionary(f => f.Path, StringComparer.Ordinal);

        string Verb(FileChange f, string what) => f.Kind switch
        {
            ChangeKind.Added => $"{what} is new",
            ChangeKind.Removed => $"{what} was removed",
            _ => $"{what} changed",
        };

        foreach (var skill in Files.Where(f => f.Path.StartsWith("skills/", StringComparison.Ordinal)).GroupBy(f => f.Path.Split('/')[1]))
        {
            var f = skill.FirstOrDefault(x => x.Path.EndsWith("/SKILL.md", StringComparison.Ordinal)) ?? skill.First();
            SharedSkills.Add(new RelatedChange("Skill", Verb(f, $"Shared skill {skill.Key}"), f.Path));
        }

        if (Blueprint is null || changed.Count == 0) return;

        WorkerModel? Worker(string? name) => name is null ? null : After.Workers.GetValueOrDefault(name) ?? Before.Workers.GetValueOrDefault(name);

        void AddWorker(ScopeComparison scope, string key, string? workerName)
        {
            if (workerName is null) return;
            var worker = Worker(workerName);
            var folder = $"workers/{workerName}/";
            if (worker is not null && changed.TryGetValue(worker.Path, out var wf)) scope.Add(key, new RelatedChange("Worker", Verb(wf, $"Worker {workerName}"), wf.Path));

            foreach (var skill in Files.Where(f => f.Path.StartsWith(folder + "skills/", StringComparison.Ordinal)).GroupBy(f => f.Path[(folder.Length + "skills/".Length)..].Split('/')[0]))
            {
                var f = skill.FirstOrDefault(x => x.Path.EndsWith("/SKILL.md", StringComparison.Ordinal)) ?? skill.First();
                scope.Add(key, new RelatedChange("Skill", Verb(f, $"Skill {skill.Key} of {workerName}"), f.Path));
            }

            var runner = worker?.Runner ?? After.WorkerDefaults.Str("runner");
            if (runner is not null && (After.Runners.GetValueOrDefault(runner) ?? Before.Runners.GetValueOrDefault(runner)) is { } rm
                && changed.TryGetValue(rm.Path, out var rf))
                scope.Add(key, new RelatedChange("Runner", Verb(rf, $"Runner {runner}, used by {workerName},"), rf.Path));
        }

        void AddAutomations(ScopeComparison scope, string key, Func<AutomationModel, bool> targets)
        {
            foreach (var a in After.Automations.Concat(Before.Automations.Where(b => After.Automations.All(x => x.Path != b.Path))))
            {
                if (targets(a) && changed.TryGetValue(a.Path, out var af)) scope.Add(key, new RelatedChange("Automation", Verb(af, $"Automation {a.Name}"), af.Path));
            }
        }

        foreach (var scope in Blueprint.All())
        {
            AddWorker(scope, StartKey, scope.Merged.Worker);
            foreach (var st in scope.Merged.Stages)
            {
                if (scope.StageState(st.Name)?.Kind is ChangeKind.Added or ChangeKind.Removed) continue;
                if (st.Kind != StageKind.Imported) AddWorker(scope, st.Name, st.Worker);
                if (st.PromptFile is { } pf && changed.TryGetValue(pf, out var pfc)) scope.Add(st.Name, new RelatedChange("Prompt", Verb(pfc, $"Prompt {pf}"), pf));
                AddAutomations(scope, st.Name, a => a.Stage == st.Name);
            }
        }

        // Automations that hand work to a worker rather than a stage start at the top of the blueprint.
        AddAutomations(Blueprint, StartKey, a => a.Stage is null && (a.Worker is null || a.Worker == Blueprint.Merged.Worker));
    }

    // ---- resources ----------------------------------------------------------------------------------------------

    private void CompareResources()
    {
        Compare("Workers", "worker", m => m.Workers.Values, "instructions");
        Compare("Automations", "automation", m => m.Automations, "instructions");
        Compare("Runners", "runner", m => m.Runners.Values, null);
        Compare("Scorers", "scorer", m => m.Scorers, "rubric");
        Compare("Webhooks", "webhook", m => m.Webhooks, null);
        Compare("Skills", "skill", m => m.Skills.Concat(m.Workers.Values.SelectMany(w => w.Skills)), "content");
        Compare("Benchmarks", "benchmark", m => m.Benchmarks.Cast<Resource>().Concat(m.Benchmarks.SelectMany(b => b.Tasks)), null);
        Compare("Imports", "import", m => m.Imports.Values, null);
    }

    private void Compare(string group, string noun, Func<FactoryModel, IEnumerable<Resource>> select, string? bodyName)
    {
        var a = select(Before).GroupBy(r => r.Path).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var b = select(After).GroupBy(r => r.Path).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var path in a.Keys.Union(b.Keys).OrderBy(p => p, StringComparer.Ordinal))
        {
            a.TryGetValue(path, out var old);
            b.TryGetValue(path, out var @new);
            var name = (@new ?? old)!.Name;
            if (old is null)
            {
                Items.Add(new ChangeItem(group, ChangeKind.Added, $"Added {noun} {name}", @new!.Description is { } about ? FieldChange.Short(about, 90) : null) { FilePath = path });
                continue;
            }

            if (@new is null)
            {
                Items.Add(new ChangeItem(group, ChangeKind.Removed, $"Removed {noun} {name}") { FilePath = path });
                continue;
            }

            if (old.File.Text == @new.File.Text) continue;
            var fields = new List<FieldChange>();
            Diff(old.Root, @new.Root, "", fields, []);
            var parts = fields.Select(f => f.Summary).ToList();
            if (bodyName is not null && Normalize(old.Body) != Normalize(@new.Body)) parts.Add($"{bodyName} changed");
            if (parts.Count == 0) parts.Add("formatting or comments changed");
            Items.Add(new ChangeItem(group, ChangeKind.Changed, $"Changed {noun} {name}",
                string.Join(" · ", parts.Take(3).Concat(parts.Count > 3 ? [$"+{parts.Count - 3} more"] : []))) { FilePath = path });
        }
    }

    // ---- factory settings ---------------------------------------------------------------------------------------

    private void CompareSettings()
    {
        var fields = new List<FieldChange>();
        Diff(Before.Root, After.Root, "", fields, ["blueprint"]);
        foreach (var f in fields)
        {
            Items.Add(new ChangeItem("Settings", f.Before is null ? ChangeKind.Added : f.After is null ? ChangeKind.Removed : ChangeKind.Changed, f.Field, f.ValueSummary) { FilePath = "factory.yaml" });
        }

        if (fields.Count == 0 && Files.Any(f => f.Path == "factory.yaml") && Items.All(i => i.FilePath != "factory.yaml"))
            Items.Add(new ChangeItem("Settings", ChangeKind.Changed, "factory.yaml", "formatting or comments changed") { FilePath = "factory.yaml" });
    }

    /// <summary>Compares two YAML trees setting by setting (keys joined with dots).</summary>
    internal static void Diff(YamlNode? before, YamlNode? after, string prefix, List<FieldChange> into, string[] skipTopLevel)
    {
        var a = new Dictionary<string, string>(StringComparer.Ordinal);
        var b = new Dictionary<string, string>(StringComparer.Ordinal);
        Flatten(before, prefix, a, skipTopLevel);
        Flatten(after, prefix, b, skipTopLevel);
        var keys = a.Keys.Concat(b.Keys.Where(k => !a.ContainsKey(k))).ToList();
        foreach (var k in keys)
        {
            a.TryGetValue(k, out var x);
            b.TryGetValue(k, out var y);
            if (Normalize(x) != Normalize(y)) into.Add(new FieldChange(k, x, y));
        }
    }

    /// <summary>A YAML value as "dotted.key: value" pairs, the way comparisons name settings.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Flattened(YamlNode? node, params string[] skipTopLevel)
    {
        var into = new Dictionary<string, string>(StringComparer.Ordinal);
        Flatten(node, "", into, skipTopLevel);
        return into.ToList();
    }

    private static void Flatten(YamlNode? node, string prefix, Dictionary<string, string> into, string[] skip)
    {
        switch (node)
        {
            case YamlMappingNode m:
                foreach (var (key, value, _) in m.Entries())
                {
                    if (prefix.Length == 0 && skip.Contains(key)) continue;
                    Flatten(value, prefix.Length == 0 ? key : $"{prefix}.{key}", into, skip);
                }

                break;
            case YamlSequenceNode s when s.Children.All(c => c is YamlScalarNode):
                into[prefix] = string.Join(", ", s.Children.Select(c => ((YamlScalarNode)c).Value));
                break;
            case YamlSequenceNode s:
                for (var i = 0; i < s.Children.Count; i++)
                {
                    var item = s.Children[i];
                    var label = item.Str("owner") is { } o && item.Str("name") is { } n ? $"{o}/{n}"
                        : item.Str("name") ?? item.Str("stage") ?? item.Str("type") ?? (item.Str("provider") is { } p ? $"{p} {item.Str("event")}".Trim() : null) ?? i.ToString();
                    Flatten(item, $"{prefix}[{label}]", into, skip);
                }

                break;
            case YamlScalarNode sc:
                into[prefix] = sc.Value ?? "";
                break;
        }
    }
}
