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

    /// <summary>Canonical identity (path-derived unless noted).</summary>
    public string Name { get; protected init; }

    public string Path => File.Path;

    public string? Description => Root.Str("description");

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

    /// <summary>Role after defaults (SPEC §5.2): omitted or null is custom unless inherited from a shared worker.</summary>
    public string EffectiveRole => DeclaredRole ?? (Extends is not null && !Root.Has("workerRole") ? "inherited" : "custom");

    public bool IsForeman => DeclaredRole == "foreman";

    public string? Model => Root.Str("model");

    public YamlMappingNode? Harness => Root.Map("harness");

    public string? Runner => Root.Str("runner");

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

    public string? Worker => Root.Str("worker");

    public string? Stage => Root.Str("stage");

    public string? Extends => Root.Get("extends").AsString();

    public List<TriggerModel> Triggers { get; } = [];
}

public sealed class RunnerModel(FactoryFile file, ParsedYaml? yaml, string? body) : Resource(file, yaml, body)
{
    public string Os => Root.Get("platform").Str("os") ?? (Root.Has("extends") ? "inherited" : "linux");

    public string? Arch => Root.Get("platform").Str("arch");

    public string? Image => Root.Get("platform").Get("linux").Str("dockerImage");

    public string? Shape => Root.Get("instanceShape") is YamlMappingNode m
        ? string.Join(" · ", new[] { m.Str("vcpus") is { } c ? $"{c} vCPU" : null, m.Str("memoryGb") is { } g ? $"{g} GB" : null }.Where(x => x is not null))
        : null;

    public IReadOnlyList<string> SetupCommands => Root.StrList("setupCommands");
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

    public IReadOnlyList<string> Workers => Root.StrList("workers");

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
