using Ofs.Core.Model;
using Ofs.Core.Workspace;
using Ofs.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace Ofs.Core.Sharing;

/// <summary>A shared blueprint as read from its source.</summary>
public sealed record BorrowedBlueprint(string Name, FactoryFile File, ParsedYaml Yaml, YamlMappingNode Graph);

/// <summary>
/// One import whose source was loaded: the parts it selects (bundles plus selectors) and those parts read as models.
/// Parts are keyed by their plain name in the source; borrowed models are named <c>@alias/name</c>.
/// </summary>
public sealed class SharedImport
{
    internal SharedImport(string alias, ImportSpec spec, SharedSource source, ImportModel file)
    {
        Alias = alias;
        Spec = spec;
        Source = source;
        File = file;
    }

    public string Alias { get; }

    public ImportSpec Spec { get; }

    public SharedSource Source { get; }

    /// <summary>The factory's <c>imports/&lt;alias&gt;.yaml</c>.</summary>
    public ImportModel File { get; }

    /// <summary>The names selected per kind, in the order the import lists them.</summary>
    public Dictionary<string, List<string>> Selected { get; } = new(StringComparer.Ordinal);

    public SortedDictionary<string, WorkerModel> Workers { get; } = new(StringComparer.Ordinal);

    public SortedDictionary<string, RunnerModel> Runners { get; } = new(StringComparer.Ordinal);

    public SortedDictionary<string, ScorerModel> Scorers { get; } = new(StringComparer.Ordinal);

    public SortedDictionary<string, AutomationModel> Automations { get; } = new(StringComparer.Ordinal);

    public SortedDictionary<string, SkillModel> Skills { get; } = new(StringComparer.Ordinal);

    public SortedDictionary<string, BorrowedBlueprint> Blueprints { get; } = new(StringComparer.Ordinal);

    /// <summary>The files of the selected parts.</summary>
    public List<FactoryFile> Files { get; } = [];

    /// <summary>Every part read from the source as a model.</summary>
    public IEnumerable<Resource> Resources => Workers.Values.Cast<Resource>().Concat(Runners.Values).Concat(Scorers.Values)
        .Concat(Automations.Values).Concat(Skills.Values);

    public bool IsSelected(string kind, string name) => Selected.TryGetValue(kind, out var names) && names.Contains(name);

    /// <summary>"Uno Platform factory components", else the repository.</summary>
    public string Title => Source.Title;
}
