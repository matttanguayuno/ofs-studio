using Ofs.Core.Workspace;
using Ofs.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace Ofs.Core.Model;

/// <summary>The parsed, cross-linked view of a Factory tree.</summary>
public sealed class FactoryModel
{
    public const string SpecVersion = "0.2.0";

    public FactoryModel(FactoryWorkspace workspace) => Workspace = workspace;

    public FactoryWorkspace Workspace { get; }

    public ParsedYaml? FactoryYaml { get; internal set; }

    public YamlNode? Root => FactoryYaml?.Root;

    public string? SchemaVersion => Root.Str("schemaVersion");

    public bool IsSupportedVersion => SchemaVersion == SpecVersion;

    public string Name => Root.Str("name") ?? Workspace.DisplayName;

    public string? Description => Root.Str("description");

    public List<RepositoryRef> Repositories { get; } = [];

    public IReadOnlyList<string> CodeForges => Root.StrList("codeForges");

    public IReadOnlyList<string> Secrets => Root.StrList("secrets");

    public IReadOnlyList<string> Integrations => Root.Items("integrations").Select(i => i.Str("type")).OfType<string>().ToList();

    public IReadOnlyList<string> Extends => Root.StrList("extends");

    /// <summary><c>workerDefaults</c>, or its deprecated alias <c>agentDefaults</c>.</summary>
    public YamlMappingNode? WorkerDefaults => Root.Map("workerDefaults") ?? Root.Map("agentDefaults");

    public string WorkerDefaultsKey => Root.Has("workerDefaults") || !Root.Has("agentDefaults") ? "workerDefaults" : "agentDefaults";

    public YamlMappingNode? ScorerDefaults => Root.Map("scorerDefaults");

    public BlueprintModel? Blueprint { get; internal set; }

    public SortedDictionary<string, WorkerModel> Workers { get; } = new(StringComparer.Ordinal);

    public List<AutomationModel> Automations { get; } = [];

    public SortedDictionary<string, RunnerModel> Runners { get; } = new(StringComparer.Ordinal);

    public List<WebhookModel> Webhooks { get; } = [];

    public List<ScorerModel> Scorers { get; } = [];

    public List<BenchmarkSuiteModel> Benchmarks { get; } = [];

    public List<SkillModel> Skills { get; } = [];

    public SortedDictionary<string, ImportModel> Imports { get; } = new(StringComparer.Ordinal);

    public List<Resource> Others { get; } = [];

    public IEnumerable<WorkerModel> Foremen => Workers.Values.Where(w => w.IsForeman);

    /// <summary>The Factory's foreman: the local worker declaring <c>workerRole: foreman</c>.</summary>
    public WorkerModel? Foreman => Foremen.FirstOrDefault();

    public Resource? ResourceFor(string path) =>
        Workers.Values.Cast<Resource>()
            .Concat(Automations).Concat(Runners.Values).Concat(Webhooks).Concat(Scorers).Concat(Benchmarks)
            .Concat(Benchmarks.SelectMany(b => b.Tasks)).Concat(Skills).Concat(Workers.Values.SelectMany(w => w.Skills))
            .Concat(Imports.Values).Concat(Others)
            .FirstOrDefault(r => r.Path == path);

    /// <summary>True when <paramref name="reference"/> names an import alias (<c>alias/name</c>) or a Warp-hosted component.</summary>
    public bool IsSharedReference(string reference)
    {
        var slash = reference.IndexOf('/');
        if (slash <= 0) return false;
        var alias = reference[..slash];
        return alias == "warp" || Imports.ContainsKey(alias);
    }

    public bool WorkerExists(string reference) => Workers.ContainsKey(reference) || IsSharedReference(reference)
        || Workers.ContainsKey("@" + reference);

    public bool RunnerExists(string reference) => Runners.ContainsKey(reference) || IsSharedReference(reference)
        || Runners.ContainsKey("@" + reference);
}
