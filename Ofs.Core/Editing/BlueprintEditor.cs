using Ofs.Core.Model;
using Ofs.Core.Yaml;

namespace Ofs.Core.Editing;

/// <summary>Blueprint operations expressed as surgical edits of factory.yaml text.</summary>
public static class BlueprintEditor
{
    /// <summary>Canonical order of stage keys, used to decide where a newly added key goes.</summary>
    public static readonly string[] StageKeyOrder =
        ["displayName", "description", "worker", "extends", "params", "staffing", "workers", "gateOverrides", "inputs", "outputs", "prompt", "gates", "start", "stages", "to"];

    public static readonly string[] EditableStageFields = ["displayName", "description", "worker", "inputs", "outputs", "prompt"];

    private static IReadOnlyList<string> After(string key) => StageKeyOrder.SkipWhile(k => k != key).Skip(1).ToList();

    /// <summary>Normalizes editor text (CR line endings from text boxes) and keeps multi-line values as clipped blocks.</summary>
    public static string? NormalizeText(string? value)
    {
        if (value is null) return null;
        var v = value.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd();
        return v.Contains('\n') ? v + "\n" : v;
    }

    /// <summary>Sets a stage field. Empty values remove optional fields.</summary>
    public static string SetStageField(string text, BlueprintStage stage, string field, string? value)
    {
        value = NormalizeText(value);
        var required = field is "worker" or "prompt" && stage.Kind == StageKind.Leaf;
        if (string.IsNullOrWhiteSpace(value) && !required) value = null;
        if (value is null && required) return text;
        return YamlEditor.SetScalar(text, [.. stage.Path, field], value, After(field));
    }

    public static string SetScopeWorker(string text, BlueprintScope scope, string worker) =>
        YamlEditor.SetScalar(text, [.. scope.Path, "worker"], worker, ["start", "stages"]);

    private static object[] ToPath(BlueprintScope scope, BlueprintStage? stage) =>
        stage is null ? [.. scope.Path, "start", "to"] : [.. stage.Path, "to"];

    private static List<BlueprintEdge> EdgesOf(BlueprintScope scope, BlueprintStage? stage) => stage is null ? scope.StartEdges : stage.Edges;

    private static List<KeyValuePair<string, object>> EdgeItem(string target, string when) =>
        [new("stage", target), new("when", when)];

    public const string PlaceholderWhen = "Describe when this transition applies.";

    /// <summary>Updates the target and/or condition of edge <paramref name="index"/> (stage == null means start).</summary>
    public static string SetEdge(string text, BlueprintScope scope, BlueprintStage? stage, int index, string target, string? when)
    {
        var path = ToPath(scope, stage);
        var edges = EdgesOf(scope, stage);
        when = NormalizeText(when);
        var isSimple = stage?.HasSimpleTo ?? scope.StartEdges is [{ IsConditional: false }];
        if (isSimple && edges.Count == 1 && index == 0)
        {
            return string.IsNullOrWhiteSpace(when)
                ? YamlEditor.SetScalar(text, path, target)
                : YamlEditor.SetValue(text, path, new List<object> { EdgeItem(target, when!) });
        }

        text = YamlEditor.SetScalar(text, [.. path, index, "stage"], target);
        return YamlEditor.SetScalar(text, [.. path, index, "when"], string.IsNullOrWhiteSpace(when) ? PlaceholderWhen : when);
    }

    /// <summary>Adds a transition. A single unconditional edge is converted to the conditional list form first.</summary>
    public static string AddEdge(string text, BlueprintScope scope, BlueprintStage? stage, string target, string? when = null)
    {
        var path = ToPath(scope, stage);
        var edges = EdgesOf(scope, stage);
        when = string.IsNullOrWhiteSpace(when) ? PlaceholderWhen : NormalizeText(when)!;
        if (edges.Count == 0)
        {
            return stage is null
                ? YamlEditor.SetScalar(text, path, target)
                : YamlEditor.SetScalar(text, path, target, After("to"));
        }

        var isSimple = stage?.HasSimpleTo ?? scope.StartEdges is [{ IsConditional: false }];
        if (isSimple)
        {
            var existing = edges[0];
            return YamlEditor.SetValue(text, path, new List<object> { EdgeItem(existing.Target, PlaceholderWhen), EdgeItem(target, when) });
        }

        return YamlEditor.AppendItem(text, path, EdgeItem(target, when));
    }

    /// <summary>Removes a transition. Removing the last one of a stage leaves <c>to: end</c> (to is required).</summary>
    public static string RemoveEdge(string text, BlueprintScope scope, BlueprintStage? stage, int index)
    {
        var path = ToPath(scope, stage);
        var edges = EdgesOf(scope, stage);
        if (edges.Count <= 1)
        {
            return stage is null ? text : YamlEditor.SetScalar(text, path, "end");
        }

        if (edges.Count == 2 && edges.All(e => e.IsConditional))
        {
            // Keep the list form; a one-item conditional list is valid and keeps the remaining condition.
        }

        return YamlEditor.Remove(text, [.. path, index]);
    }

    /// <summary>Moves a conditional edge up or down (edges are evaluated in order).</summary>
    public static string MoveEdge(string text, BlueprintScope scope, BlueprintStage? stage, int index, int delta)
    {
        var edges = EdgesOf(scope, stage);
        var j = index + delta;
        if (j < 0 || j >= edges.Count || edges.Any(e => !e.IsConditional)) return text;
        var reordered = edges.Select(e => (object)EdgeItem(e.Target, e.When ?? PlaceholderWhen)).ToList();
        (reordered[index], reordered[j]) = (reordered[j], reordered[index]);
        return YamlEditor.SetValue(text, ToPath(scope, stage), reordered);
    }

    public static string NewStageName(BlueprintModel model, string baseName = "new-stage")
    {
        var name = baseName;
        for (var i = 2; model.FindStage(name) is not null; i++) name = $"{baseName}-{i}";
        return name;
    }

    /// <summary>Appends a leaf stage to a scope, staffed by the scope's worker, going to <paramref name="to"/> (end by default).</summary>
    public static string AddStage(string text, BlueprintScope scope, string name, string? worker = null, string? prompt = null, string to = "end")
    {
        var stage = new List<KeyValuePair<string, object>>
        {
            new("worker", worker ?? scope.Worker ?? "foreman"),
            new("prompt", prompt ?? "Describe what this stage should do."),
            new("to", to),
        };
        return YamlEditor.AddEntry(text, [.. scope.Path, "stages"], name, stage);
    }

    /// <summary>Deletes a stage and repairs edges that pointed to it.</summary>
    public static string DeleteStage(string text, BlueprintStage stage)
    {
        var scope = stage.Scope;
        if (scope.Stages.Count <= 1) throw new YamlEditor.EditException("A workflow needs at least one stage.");
        text = YamlEditor.Remove(text, stage.Path);

        // Re-read after each change: indexes shift as edges are removed.
        for (var guard = 0; guard < 100; guard++)
        {
            var doc = ParsedYaml.Parse(text, null);
            var bp = BlueprintModel.Read(doc);
            var s = bp?.AllScopes().FirstOrDefault(x => x.Path.SequenceEqual(scope.Path));
            if (s is null) break;

            var changed = false;
            foreach (var other in s.Stages.Prepend(null))
            {
                var edges = other is null ? s.StartEdges : other.Edges;
                var i = edges.FindIndex(e => e.Target == stage.Name);
                if (i < 0) continue;
                text = other is null
                    ? (edges.Count <= 1 ? YamlEditor.SetScalar(text, [.. s.Path, "start", "to"], s.Stages.First().Name) : RemoveEdge(text, s, null, i))
                    : RemoveEdge(text, s, other, i);
                changed = true;
                break;
            }

            if (!changed) break;
        }

        return text;
    }

    /// <summary>Renames a stage and updates every edge in factory.yaml that targets it.</summary>
    public static string RenameStage(string text, BlueprintStage stage, string newName)
    {
        newName = newName.Trim();
        if (newName.Length == 0 || newName.Contains('/') || newName is "start" or "end" or "foreman")
            throw new YamlEditor.EditException($"'{newName}' is not a valid stage name.");

        var doc = ParsedYaml.Parse(text, null);
        if (BlueprintModel.Read(doc)?.FindStage(newName) is not null) throw new YamlEditor.EditException($"A stage named '{newName}' already exists.");
        text = YamlEditor.RenameKey(text, stage.Path, newName);

        var bp = BlueprintModel.Read(ParsedYaml.Parse(text, null))!;
        var scope = bp.AllScopes().First(x => x.Path.SequenceEqual(stage.Scope.Path));
        foreach (var other in scope.Stages.Cast<BlueprintStage?>().Prepend(null))
        {
            var edges = other is null ? scope.StartEdges : other.Edges;
            var path = ToPath(scope, other);
            foreach (var e in edges.Where(e => e.Target == stage.Name))
            {
                text = e.IsConditional ? YamlEditor.SetScalar(text, [.. path, e.Index, "stage"], newName) : YamlEditor.SetScalar(text, path, newName);
            }
        }

        return text;
    }

    public static string AddGate(string text, BlueprintStage stage, string name)
    {
        var gate = new List<KeyValuePair<string, object>>
        {
            new("prompt", "Describe what the reviewer should check and decide."),
            new("outputs", "'approved' to continue, or 'revise' with feedback."),
        };
        return stage.Gates.Count == 0
            ? YamlEditor.SetValue(text, [.. stage.Path, "gates"], new List<KeyValuePair<string, object>> { new(name, gate) }, After("gates"))
            : YamlEditor.AddEntry(text, [.. stage.Path, "gates"], name, gate);
    }

    public static string SetGateField(string text, BlueprintStage stage, string gate, string field, string? value)
    {
        value = NormalizeText(value);
        if (string.IsNullOrWhiteSpace(value)) value = field == "when" ? null : "…";
        return YamlEditor.SetScalar(text, [.. stage.Path, "gates", gate, field], value, field == "when" ? ["prompt", "outputs"] : null);
    }

    public static string RemoveGate(string text, BlueprintStage stage, string gate) =>
        stage.Gates.Count <= 1
            ? YamlEditor.Remove(text, [.. stage.Path, "gates"])
            : YamlEditor.Remove(text, [.. stage.Path, "gates", gate]);
}
