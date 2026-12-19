using Ofs.Core.Workspace;
using Ofs.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace Ofs.Core.Model;

/// <summary>A parsed Factory file: YAML document or Markdown with frontmatter.</summary>
public abstract class Resource
{
    protected Resource(FactoryFile file, ParsedYaml? yaml, string? body)
    {
        File = file;
        Yaml = yaml;
        Body = body;
        Name = file.Name ?? file.Path;
    }

    public FactoryFile File { get; }

    public ParsedYaml? Yaml { get; }

    public YamlNode? Root => Yaml?.Root;

    /// <summary>Markdown body (prompt or rubric) for frontmatter files.</summary>
    public string? Body { get; }

    /// <summary>Canonical identity (path-derived unless noted). Borrowed parts are named <c>@alias/name</c>.</summary>
    public string Name { get; protected internal init; }

    public string Path => File.Path;

    /// <summary>The import alias a borrowed part comes from; null for the factory's own parts.</summary>
    public string? BorrowedFrom => File.BorrowedFrom;

    public bool IsBorrowed => File.IsBorrowed;

    /// <summary>The shared part this one extends, once the shared source is loaded (SPEC §4.1).</summary>
    public Resource? Base { get; internal set; }

    /// <summary>The name without the <c>@alias/</c> of a borrowed part.</summary>
    public string ShortName => IsBorrowed && Name.StartsWith('@') && Name.IndexOf('/') is var i and > 0 ? Name[(i + 1)..] : Name;

    public string? Description => Root.Str("description") ?? Base?.Description;

    /// <summary>
    /// Inside a shared source, plain names refer to the same source; from the factory they are <c>alias/name</c>.
    /// </summary>
    protected string? Qualify(string? reference) =>
        reference is not null && BorrowedFrom is { } alias && !reference.Contains('/') ? $"{alias}/{reference}" : reference;

    public int LineOf(YamlNode? node) => node is null || Yaml is null ? 1 : Yaml.LineOf(node);

    public int LineOfKey(string key) => Root.KeyNode(key) is { } k ? LineOf(k) : 1;

    /// <summary>Path prefix for an imported-component override (<c>@alias/name</c>).</summary>
    public bool IsDirectImportOverride => Name.StartsWith('@');
}

public sealed record RepositoryRef(string Owner, string Name, string? CodeForge, bool Deferred, int Line)
{
    public string Slug => $"{Owner}/{Name}";

    /// <summary>
    /// The repository's web page, when its code forge (its own, or the factory's only one) has known URLs; otherwise null.
    /// </summary>
    public string? WebUrl(IReadOnlyList<string> factoryForges)
    {
        var forge = CodeForge ?? (factoryForges.Count == 1 ? factoryForges[0] : null);
        return forge?.Trim().ToLowerInvariant() switch
        {
            "github" => $"https://github.com/{Slug}",
            "gitlab" => $"https://gitlab.com/{Slug}",
            "bitbucket" => $"https://bitbucket.org/{Slug}",
            _ => null,
        };
    }
}

public sealed class WorkerModel(FactoryFile file, ParsedYaml? yaml, string? body) : Resource(file, yaml, body)
{
    /// <summary>Lower-cased: Warp Factories writes roles in capitals (<c>FOREMAN</c>); the 0.2.0 schema reports that separately.</summary>
    public string? DeclaredRole => Root.Str("workerRole")?.ToLowerInvariant();

    public string? Extends => Root.Get("extends") switch
    {
        YamlScalarNode s => s.Value,
        YamlMappingNode m => m.Str("name") is { } n ? $"{m.Get("source").Summarize(40)} › {n}" : null,
        _ => null,
    };

    /// <summary>The shared worker this one extends, once its source is loaded.</summary>
    public WorkerModel? BaseWorker => Base as WorkerModel;

    /// <summary>
    /// Role after defaults (SPEC §5.2): omitted or null is custom unless inherited from a shared worker, which is
    /// "inherited" until the shared worker is loaded.
    /// </summary>
    public string EffectiveRole => DeclaredRole
        ?? (Root.Has("workerRole") ? "custom" : BaseWorker?.EffectiveRole ?? (Extends is not null ? "inherited" : "custom"));

    public bool IsForeman => EffectiveRole == "foreman";

    public string? Model => Root.Str("model") ?? (Root.Has("harness") ? null : BaseWorker?.Model);

    public YamlMappingNode? Harness => Root.Map("harness") ?? (Root.Has("model") ? null : BaseWorker?.Harness);

    /// <summary>The runner it names, or the one its shared worker names (as <c>alias/name</c>).</summary>
    public string? Runner => Qualify(Root.Str("runner")) ?? (Root.Has("runner") ? null : BaseWorker?.Runner);

    public IReadOnlyList<string>? SpawnableBy => Root.Has("spawnableBy") ? Root.StrList("spawnableBy") : null;

    public IEnumerable<YamlNode> RequiredRepos => Root.Items("requiredRepos");

    public List<SkillModel> Skills { get; } = [];
}

public sealed record TriggerModel(string? Provider, string? Event, YamlNode? Filter, string? Cron, string? ScheduleName, int Line)
{
    public bool IsSchedule => Provider == "schedule";

    public string Summary
    {
        get
        {
            var s = $"{Provider ?? "?"} · {Event ?? "?"}";
            if (Cron is not null) s += $" · {Cron}";
            return s;
        }
    }
}

public sealed class AutomationModel : Resource
{
    public AutomationModel(FactoryFile file, ParsedYaml? yaml, string? body) : base(file, yaml, body)
    {
        foreach (var t in Root.Items("triggers"))
        {
            Triggers.Add(new TriggerModel(t.Str("provider"), t.Str("event"), t.Get("filter"),
                t.Get("schedule").Str("cron"), t.Get("schedule").Str("name"), LineOf(t)));
        }
    }

    public string Title => Root.Str("displayName") ?? Name;

    public bool Enabled => Root.Bool("enabled") ?? true;

    public string? Worker => Qualify(Root.Str("worker"));

    public string? Stage => Root.Str("stage");

    public string? Extends => Root.Get("extends").AsString();

    public List<TriggerModel> Triggers { get; } = [];
}

public sealed class RunnerModel(FactoryFile file, ParsedYaml? yaml, string? body) : Resource(file, yaml, body)
{
    private RunnerModel? BaseRunner => Base as RunnerModel;

    public string Os => Root.Get("platform").Str("os") ?? BaseRunner?.Os ?? (Root.Has("extends") ? "inherited" : "linux");

    public string? Arch => Root.Get("platform").Str("arch") ?? BaseRunner?.Arch;

    public string? Image => Root.Get("platform").Get("linux").Str("dockerImage") ?? BaseRunner?.Image;

    public string? Shape => Root.Get("instanceShape") is YamlMappingNode m
        ? string.Join(" · ", new[] { m.Str("vcpus") is { } c ? $"{c} vCPU" : null, m.Str("memoryGb") is { } g ? $"{g} GB" : null }.Where(x => x is not null))
        : BaseRunner?.Shape;

    public IReadOnlyList<string> SetupCommands => Root.Has("setupCommands") ? Root.StrList("setupCommands") : BaseRunner?.SetupCommands ?? [];
}

public sealed class WebhookModel(FactoryFile file, ParsedYaml? yaml, string? body) : Resource(file, yaml, body)
{
    public string AuthMode => Root.Str("authMode") ?? "token";

    public string? SecretName => Root.Str("secretName");
}

public sealed record ScorerLabel(string? Value, double? Score, string? Description);

public sealed class ScorerModel : Resource
{
    public ScorerModel(FactoryFile file, ParsedYaml? yaml, string? body) : base(file, yaml, body)
    {
        Slug = file.Name ?? file.Path;
        Name = Root.Str("name") ?? Slug;
    }

    /// <summary>Stable filesystem slug; <see cref="Resource.Name"/> holds the display identity (SPEC §2).</summary>
    public string Slug { get; }

    public IReadOnlyList<string> Workers => Root.StrList("workers").Select(w => Qualify(w)!).ToList();

    public IReadOnlyList<string> Stages => Root.StrList("stages");

    public string? ScopeMode => Root.Str("scopeMode");

    public double? PassingScore => Root.Number("passingScore");

    public double SamplingRate => Root.Number("samplingRate") ?? 100;

    public IReadOnlyList<ScorerLabel> Labels => Root.Items("labels")
        .Select(l => new ScorerLabel(l.Str("value"), l.Number("score"), l.Str("description"))).ToList();

    public string TargetSummary => Workers.Count > 0 ? "workers: " + string.Join(", ", Workers)
        : Stages.Count > 0 ? "stages: " + string.Join(", ", Stages)
        : ScopeMode is not null ? "whole task" : "inherited";
}

public sealed class BenchmarkTaskModel(FactoryFile file, ParsedYaml? yaml, string? body) : Resource(file, yaml, body)
{
    public string Suite => File.Group ?? "";

    public string Title => Root.Str("title") ?? Name;
}

public sealed class BenchmarkSuiteModel : Resource
{
    public BenchmarkSuiteModel(FactoryFile file, ParsedYaml? yaml, string? body) : base(file, yaml, body)
    {
        Slug = file.Name ?? file.Path;
        Name = Root.Str("name") ?? Slug;
    }

    public string Slug { get; }

    public IReadOnlyList<string> TaskSlugs => Root.StrList("tasks");

    public IReadOnlyList<string> ConfigurationNames => Root.Items("configurations").Select(c => c.Str("name") ?? "?").ToList();

    public List<BenchmarkTaskModel> Tasks { get; } = [];

    public string TargetSummary => Root.Str("worker") is { } w ? $"worker: {w}"
        : Root.Str("stage") is { } s ? $"stage: {s}"
        : Root.Str("scopeMode") is not null ? "whole task" : "?";
}

public sealed class SkillModel : Resource
{
    public SkillModel(FactoryFile file, ParsedYaml? yaml, string? body) : base(file, yaml, body)
    {
        Name = Root.Str("name") ?? file.Name ?? file.Path;
        Folder = file.Name ?? "";
    }

    public string Folder { get; }

    /// <summary>Worker that owns the skill, or null for Factory-wide skills.</summary>
    public string? Worker => File.Group;
}

public sealed class ImportModel(FactoryFile file, ParsedYaml? yaml, string? body) : Resource(file, yaml, body)
{
    public string Source => Root.Get("source") switch
    {
        YamlScalarNode s => s.Value ?? "",
        YamlMappingNode m => $"{m.Str("owner")}/{m.Str("repo")}" + (m.Str("ref") is { } r ? $"@{r}" : ""),
        _ => "",
    };
}

public sealed class GenericResource(FactoryFile file, ParsedYaml? yaml, string? body) : Resource(file, yaml, body);
