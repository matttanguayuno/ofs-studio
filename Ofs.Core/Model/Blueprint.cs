using Ofs.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace Ofs.Core.Model;

public enum StageKind
{
    /// <summary>A stage with a prompt, run by a worker.</summary>
    Leaf,

    /// <summary>An inline nested scope with its own start and stages.</summary>
    Scope,

    /// <summary>A scope imported with <c>extends</c>.</summary>
    Imported,
}

/// <summary>A transition. <see cref="Target"/> is a sibling stage name or <c>end</c>.</summary>
public sealed record BlueprintEdge(string Target, string? When, int Index, bool IsConditional, int Line);

public sealed record BlueprintGate(string Name, string? When, string? Prompt, string? Outputs, int Line);

/// <summary>A Blueprint scope: the root graph or the inside of a nested stage.</summary>
public sealed class BlueprintScope
{
    public BlueprintScope(BlueprintStage? owner, BlueprintScope? parent, object[] path)
    {
        Owner = owner;
        Parent = parent;
        Path = path;
    }

    /// <summary>Stage that contains this scope; null for the root.</summary>
    public BlueprintStage? Owner { get; }

    public BlueprintScope? Parent { get; }

    /// <summary>Key path of the scope mapping in factory.yaml.</summary>
    public object[] Path { get; }

    public string? Worker { get; internal set; }

    public string? Extends { get; internal set; }

    public List<BlueprintEdge> StartEdges { get; } = [];

    public int StartLine { get; internal set; }

    public List<BlueprintStage> Stages { get; } = [];

    public string Title => Owner?.Title ?? "Blueprint";

    public BlueprintStage? Find(string name) => Stages.FirstOrDefault(s => s.Name == name);

    public IEnumerable<BlueprintScope> Ancestry()
    {
        for (var s = this; s is not null; s = s.Parent) yield return s;
    }
}

public sealed class BlueprintStage
{
    public BlueprintStage(string name, BlueprintScope scope, object[] path)
    {
        Name = name;
        Scope = scope;
        Path = path;
    }

    public string Name { get; }

    public BlueprintScope Scope { get; }

    public object[] Path { get; }

    public StageKind Kind { get; internal set; }

    public string? DisplayName { get; internal set; }

    public string? Description { get; internal set; }

    public string? Worker { get; internal set; }

    public string? Inputs { get; internal set; }

    public string? Outputs { get; internal set; }

    public string? PromptText { get; internal set; }

    public string? PromptFile { get; internal set; }

    public string? Extends { get; internal set; }

    public int Line { get; internal set; }

    public List<BlueprintGate> Gates { get; } = [];

    public List<BlueprintEdge> Edges { get; } = [];

    /// <summary>Unconditional transition declared as a plain string (<c>to: handoff</c>).</summary>
    public bool HasSimpleTo { get; internal set; }

    public BlueprintScope? Nested { get; internal set; }

    public string Title => string.IsNullOrWhiteSpace(DisplayName) ? Humanize(Name) : DisplayName!;

    /// <summary>
    /// SPEC §5.3: a stage staffed by the scope's own worker runs inline in its session; otherwise the scope's worker
    /// dispatches it as a child run.
    /// </summary>
    public bool RunsInline => Kind == StageKind.Leaf && Worker is not null && Worker == Scope.Worker;

    public static string Humanize(string name)
    {
        var words = name.Replace('_', ' ').Replace('-', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words.Select((w, i) => i == 0 && w.Length > 0 ? char.ToUpperInvariant(w[0]) + w[1..] : w));
    }
}

public sealed class BlueprintModel
{
    public BlueprintModel(BlueprintScope root) => Root = root;

    public BlueprintScope Root { get; }

    public IEnumerable<BlueprintScope> AllScopes()
    {
        var queue = new Queue<BlueprintScope>([Root]);
        while (queue.Count > 0)
        {
            var s = queue.Dequeue();
            yield return s;
            foreach (var st in s.Stages)
            {
                if (st.Nested is not null) queue.Enqueue(st.Nested);
            }
        }
    }

    public IEnumerable<BlueprintStage> AllStages() => AllScopes().SelectMany(s => s.Stages);

    public BlueprintStage? FindStage(string name) => AllStages().FirstOrDefault(s => s.Name == name);

    public static BlueprintModel? Read(ParsedYaml yaml)
    {
        if (yaml.Root.Get("blueprint") is not YamlMappingNode bp) return null;
        var root = new BlueprintScope(null, null, ["blueprint"]);
        ReadScope(yaml, bp, root);
        return new BlueprintModel(root);
    }

    private static void ReadScope(ParsedYaml yaml, YamlMappingNode node, BlueprintScope scope)
    {
        scope.Worker = node.Str("worker");
        scope.Extends = ExtendsText(node.Get("extends"));
        if (node.Get("start") is YamlMappingNode start)
        {
            scope.StartLine = yaml.LineOf(start);
            ReadEdges(yaml, start.Get("to"), scope.StartEdges, out _);
        }

        foreach (var (name, value, key) in node.Entries("stages"))
        {
            var path = scope.Path.Append("stages").Append(name).ToArray();
            var stage = new BlueprintStage(name, scope, path) { Line = yaml.LineOf(key) };
            scope.Stages.Add(stage);
            if (value is not YamlMappingNode s) continue;

            stage.DisplayName = s.Str("displayName");
            stage.Description = s.Str("description");
            stage.Worker = s.Str("worker");
            stage.Inputs = s.Str("inputs");
            stage.Outputs = s.Str("outputs");
            stage.Extends = ExtendsText(s.Get("extends"));
            switch (s.Get("prompt"))
            {
                case YamlScalarNode p:
                    stage.PromptText = p.AsString();
                    break;
                case YamlMappingNode pm:
                    stage.PromptFile = pm.Str("file");
                    break;
            }

            foreach (var (gName, g, gKey) in s.Entries("gates"))
            {
                stage.Gates.Add(new BlueprintGate(gName, g.Str("when"), g.Str("prompt"), g.Str("outputs"), yaml.LineOf(gKey)));
            }

            ReadEdges(yaml, s.Get("to"), stage.Edges, out var simple);
            stage.HasSimpleTo = simple;

            if (stage.Extends is not null)
            {
                stage.Kind = StageKind.Imported;
            }
            else if (s.Has("stages") || s.Has("start"))
            {
                stage.Kind = StageKind.Scope;
                stage.Nested = new BlueprintScope(stage, scope, path);
                ReadScope(yaml, s, stage.Nested);
            }
        }
    }

    private static void ReadEdges(ParsedYaml yaml, YamlNode? to, List<BlueprintEdge> edges, out bool simple)
    {
        simple = false;
        switch (to)
        {
            case YamlScalarNode s when s.AsString() is { } target:
                simple = true;
                edges.Add(new BlueprintEdge(target, null, 0, false, yaml.LineOf(s)));
                break;
            case YamlSequenceNode seq:
                var i = 0;
                foreach (var item in seq.Children)
                {
                    if (item.Str("stage") is { } t) edges.Add(new BlueprintEdge(t, item.Str("when"), i, true, yaml.LineOf(item)));
                    i++;
                }

                break;
        }
    }

    private static string? ExtendsText(YamlNode? node) => node switch
    {
        YamlScalarNode s => s.AsString(),
        YamlMappingNode m => m.Str("name") is { } n ? $"{m.Get("source").Summarize(40)} › {n}" : "shared component",
        _ => null,
    };
}
