using Ofs.Core.Sharing;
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

    /// <summary>The imports whose shared source was loaded, by alias, with the parts they select.</summary>
    public SortedDictionary<string, SharedImport> Shared { get; } = new(StringComparer.Ordinal);

    /// <summary>The files of the borrowed parts the factory uses, read-only.</summary>
    public IEnumerable<FactoryFile> BorrowedFiles => Shared.Values.SelectMany(s => s.Files);

    /// <summary>
    /// Something comes from a shared component OFS Studio could not read (Warp's library, a source not loaded yet or
    /// that failed to load), so rules that need the whole factory are relaxed.
    /// </summary>
    public bool HasUnresolvedShared { get; internal set; }

    public IEnumerable<WorkerModel> Foremen => Workers.Values.Where(w => w.IsForeman);

    /// <summary>The Factory's foreman: the worker whose role, declared or borrowed, is foreman.</summary>
    public WorkerModel? Foreman => Foremen.FirstOrDefault();

    /// <summary>A worker by a reference: a local name, or <c>alias/name</c> for a borrowed or overridden one (<c>@alias/name</c>).</summary>
    public WorkerModel? FindWorker(string? reference) => reference is null ? null
        : Workers.GetValueOrDefault(reference) ?? Workers.GetValueOrDefault("@" + reference);

    public RunnerModel? FindRunner(string? reference) => reference is null ? null
        : Runners.GetValueOrDefault(reference) ?? Runners.GetValueOrDefault("@" + reference);

    /// <summary>The factory's own file, or a borrowed one (<c>@alias/path</c>).</summary>
    public FactoryFile? FindFile(string path) => Workspace.Find(path);

    public Resource? ResourceFor(string path) =>
        Workers.Values.Cast<Resource>()
            .Concat(Automations).Concat(Runners.Values).Concat(Webhooks).Concat(Scorers).Concat(Benchmarks)
            .Concat(Benchmarks.SelectMany(b => b.Tasks)).Concat(Skills).Concat(Workers.Values.SelectMany(w => w.Skills))
            .Concat(Imports.Values).Concat(Others)
            .Concat(Shared.Values.SelectMany(s => s.Resources))
            .FirstOrDefault(r => r.Path == path);

    /// <summary>True when <paramref name="reference"/> names an import alias (<c>alias/name</c>) or a Warp-hosted component.</summary>
    public bool IsSharedReference(string reference)
    {
        var slash = reference.IndexOf('/');
        if (slash <= 0) return false;
        var alias = reference[..slash];
        return alias == "warp" || Imports.ContainsKey(alias);
    }

    /// <summary>
    /// A shared reference that cannot be checked: Warp's library, or an import whose source is not loaded. References
    /// into a loaded source must name a part it selects.
    /// </summary>
    public bool IsUncheckedSharedReference(string reference) =>
        IsSharedReference(reference) && !Shared.ContainsKey(reference[..reference.IndexOf('/')]);

    public bool WorkerExists(string reference) => FindWorker(reference) is not null || IsUncheckedSharedReference(reference);

    public bool RunnerExists(string reference) => FindRunner(reference) is not null || IsUncheckedSharedReference(reference);
}
