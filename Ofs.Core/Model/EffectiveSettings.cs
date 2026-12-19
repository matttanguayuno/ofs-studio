using Ofs.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace Ofs.Core.Model;

/// <summary>One resolved execution setting and the file that supplied it.</summary>
public sealed record EffectiveSetting(string Setting, string Value, string Source, bool IsOverride);

/// <summary>Resolves the inheritance chain of SPEC.md §4: workerDefaults → worker → automation.</summary>
public static class EffectiveSettings
{
    public static IReadOnlyList<EffectiveSetting> ForWorker(FactoryModel model, WorkerModel worker)
    {
        // workerDefaults, then the shared worker it extends (and that one's base), then the worker itself.
        var chain = new List<(string Label, YamlNode? Node)> { (model.WorkerDefaultsKey, model.WorkerDefaults) };
        var bases = new List<WorkerModel>();
        for (var b = worker.BaseWorker; b is not null && !bases.Contains(b); b = b.BaseWorker) bases.Insert(0, b);
        foreach (var b in bases) chain.Add((b.Path, b.Root));
        chain.Add((worker.Path, worker.Root));
        return Resolve(model, chain, worker.Root);
    }

    public static IReadOnlyList<EffectiveSetting> ForAutomation(FactoryModel model, AutomationModel automation)
    {
        if (automation.Stage is { } stage)
        {
            var st = model.Blueprint?.FindStage(stage);
            var w = model.FindWorker(st?.Worker);
            var rows = w is null ? [] : ForWorker(model, w).ToList();
            rows.Insert(0, new EffectiveSetting("target", $"stage {stage}" + (st?.Worker is { } sw ? $" (worker {sw})" : ""), automation.Path, true));
            return rows;
        }

        var workerName = automation.Worker ?? model.Foreman?.Name;
        var worker = model.FindWorker(workerName);
        var chain = new List<(string Label, YamlNode? Node)> { (model.WorkerDefaultsKey, model.WorkerDefaults) };
        for (var b = worker?.BaseWorker; b is not null; b = b.BaseWorker) chain.Insert(1, (b.Path, b.Root));
        if (worker is not null) chain.Add((worker.Path, worker.Root));
        chain.Add((automation.Path, automation.Root));
        var result = Resolve(model, chain, automation.Root).ToList();
        result.Insert(0, new EffectiveSetting("target", $"worker {workerName ?? "?"}" + (automation.Worker is null ? " (foreman by default)" : ""), automation.Path, automation.Worker is not null));

        // requiredRepos are additive for automations (SPEC §4).
        var repos = (worker?.RequiredRepos ?? []).Concat(automation.Root.Items("requiredRepos")).Select(RepoText).Distinct().ToList();
        result.RemoveAll(r => r.Setting == "requiredRepos");
        if (repos.Count > 0) result.Add(new EffectiveSetting("requiredRepos", string.Join(", ", repos), "worker + automation", automation.Root.Has("requiredRepos")));
        return result;
    }

    private static string RepoText(YamlNode r) => $"{r.Str("owner")}/{r.Str("name")}";

    private static IReadOnlyList<EffectiveSetting> Resolve(FactoryModel model, List<(string Label, YamlNode? Node)> chain, YamlNode? leaf)
    {
        var rows = new List<EffectiveSetting>();

        // model / harness: the closest level declaring either wins; null on nullable fields inherits.
        (string Value, string Source, int Level)? inference = null;
        for (var i = chain.Count - 1; i >= 0 && inference is null; i--)
        {
            var node = chain[i].Node;
            if (node.Str("model") is { } m) inference = ($"model {m}", chain[i].Label, i);
            else if (node.Get("harness") is YamlMappingNode h)
            {
                var parts = new[] { h.Str("type"), h.Str("model"), h.Str("reasoningLevel") is { } rl ? $"reasoning {rl}" : null }.Where(p => p is not null);
                inference = ($"harness {string.Join(" · ", parts)}", chain[i].Label, i);
            }
        }

        if (inference is null && model.Extends.Count > 0) inference = ("inherited from " + string.Join(", ", model.Extends), "factory.yaml extends", 0);
        rows.Add(new EffectiveSetting("model / harness", inference?.Value ?? "runtime default", inference?.Source ?? "—", inference?.Level == chain.Count - 1 && chain.Count > 1));

        AddScalar(rows, chain, "runner", "runtime default");
        AddReplaced(rows, chain, "secrets", n => string.Join(", ", n is YamlSequenceNode s ? s.Children.Select(c => c.AsString()) : []));
        AddReplaced(rows, chain, "mcpServers", n => string.Join(", ", n.Entries().Select(e => e.Key)));

        // networkPolicy: worker overrides factory-level policy.
        var np = chain[^1].Node.Get("networkPolicy") is { } wnp && !wnp.IsExplicitNull()
            ? (wnp, chain[^1].Label)
            : model.Root.Get("networkPolicy") is { } fnp && !fnp.IsExplicitNull() ? (fnp, "factory.yaml") : ((YamlNode?)null, "—");
        rows.Add(new EffectiveSetting("networkPolicy", np.Item1 is null ? "unrestricted" : DescribePolicy(np.Item1), np.Item2, np.Item2 == chain[^1].Label));

        // hooks: worker list (or workerDefaults) then factory-level hooks appended.
        var workerHooks = chain.Skip(1).LastOrDefault(c => c.Node.Has("hooks")).Node is { } hooked ? hooked.Items("hooks") : model.WorkerDefaults.Items("hooks");
        var hooks = workerHooks.Concat(model.Root.Items("hooks")).Select(h => $"{h.Str("format")}:{h.Str("path")}").ToList();
        if (hooks.Count > 0) rows.Add(new EffectiveSetting("hooks", string.Join(", ", hooks), "worker + factory", false));

        if (leaf.Items("requiredRepos").Any())
            rows.Add(new EffectiveSetting("requiredRepos", string.Join(", ", leaf.Items("requiredRepos").Select(RepoText)), chain[^1].Label, true));

        return rows;
    }

    private static string DescribePolicy(YamlNode policy)
    {
        var allowed = policy.StrList("allowedHosts");
        var denied = policy.StrList("deniedHosts");
        if (allowed.Count == 0 && denied.Count == 0) return "deny all egress";
        return string.Join(" · ", new[] { allowed.Count > 0 ? $"allow {string.Join(", ", allowed)}" : null, denied.Count > 0 ? $"deny {string.Join(", ", denied)}" : null }.Where(x => x is not null));
    }

    private static void AddScalar(List<EffectiveSetting> rows, List<(string Label, YamlNode? Node)> chain, string key, string fallback)
    {
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            if (chain[i].Node.Str(key) is { } v)
            {
                rows.Add(new EffectiveSetting(key, v, chain[i].Label, i == chain.Count - 1 && chain.Count > 1));
                return;
            }
        }

        rows.Add(new EffectiveSetting(key, fallback, "—", false));
    }

    /// <summary>Lists and maps replace (never merge) the inherited value (SPEC §4).</summary>
    private static void AddReplaced(List<EffectiveSetting> rows, List<(string Label, YamlNode? Node)> chain, string key, Func<YamlNode, string> describe)
    {
        for (var i = chain.Count - 1; i >= 0; i--)
        {
            if (chain[i].Node.Get(key) is { } n)
            {
                var text = describe(n);
                rows.Add(new EffectiveSetting(key, text.Length == 0 ? "(cleared)" : text, chain[i].Label, i == chain.Count - 1 && chain.Count > 1));
                return;
            }
        }

        rows.Add(new EffectiveSetting(key, "none", "—", false));
    }
}
