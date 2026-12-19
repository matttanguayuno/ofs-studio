using System.Text;
using System.Text.RegularExpressions;
using Ofs.Core.GitHub;
using Ofs.Core.Workspace;
using Ofs.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace Ofs.Core.Parts;

/// <summary>The kinds of part a library lists, in the order the page shows them.</summary>
public enum PartKind
{
    Flow,
    Worker,
    Runner,
    Scorer,
    Skill,
    Automation,
}

/// <summary>One part of a library: a shared blueprint, worker, runner, scorer, skill or automation.</summary>
/// <param name="Folder">The folder that holds the part and its supporting files, or null for a single-file part.</param>
/// <param name="Facts">Short facts for the card, such as "Checks the work" or "Linux · 8 CPUs · 16 GB".</param>
public sealed record LibraryPart(PartKind Kind, string Name, string Path, string? Folder, string Description, IReadOnlyList<string> Facts);

/// <summary>A bundle of the export manifest: parts meant to be borrowed together.</summary>
public sealed record PartPack(string Name, string Title, string Description, IReadOnlyList<LibraryPart> Parts)
{
    public LibraryPart? Flow => Parts.FirstOrDefault(p => p.Kind == PartKind.Flow);

    /// <summary>A pack with a flow can be opened as a factory of its own.</summary>
    public bool CanOpen => Flow is not null;

    /// <summary>"1 flow · 5 workers · 3 machines · 1 grader · 1 skill".</summary>
    public string Summary => string.Join(" · ", Parts.GroupBy(p => p.Kind).OrderBy(g => g.Key).Select(g => PartsLibrary.Count(g.Key, g.Count())));
}

/// <summary>
/// A shared source of factory parts (OFS 0.2.0 §shared sources): its export manifest, the bundles it declares and the
/// parts they select. It can write a bundle out as a complete factory, so the pack can be seen and changed like any other.
/// </summary>
public sealed partial class PartsLibrary
{
    public const string ManifestFile = "warp-factory-component-exports.yaml";

    /// <summary>The Uno Platform parts library.</summary>
    public const string UnoOwner = "matttanguayuno";

    public const string UnoRepo = "factory-components";

    /// <summary>The alias the library suggests for <c>imports/&lt;alias&gt;.yaml</c>.</summary>
    public const string SuggestedAlias = "uno";

    private static readonly string[] s_partFolders = ["blueprints/", "workers/", "runners/", "scorers/", "skills/", "automations/"];

    private PartsLibrary(string owner, string repo, string reference, string title, string description,
        IReadOnlyList<PartPack> packs, IReadOnlyList<LibraryPart> parts, IReadOnlyDictionary<string, string> files)
    {
        Owner = owner;
        Repo = repo;
        Reference = reference;
        Title = title;
        Description = description;
        Packs = packs;
        Parts = parts;
        Files = files;
    }

    public string Owner { get; }

    public string Repo { get; }

    public string Slug => $"{Owner}/{Repo}";

    /// <summary>The branch or commit the files were read from.</summary>
    public string Reference { get; }

    public string Title { get; }

    public string Description { get; }

    public IReadOnlyList<PartPack> Packs { get; }

    /// <summary>Every part the packs select, by kind, then name.</summary>
    public IReadOnlyList<LibraryPart> Parts { get; }

    /// <summary>The files read, keyed by path from the repository root.</summary>
    public IReadOnlyDictionary<string, string> Files { get; }

    public string WebUrl => $"https://github.com/{Slug}";

    /// <summary>The part's file, or its folder, on github.com.</summary>
    public string PartUrl(LibraryPart part) => part.Folder is { } folder
        ? $"https://github.com/{Slug}/tree/{Reference}/{folder}"
        : $"https://github.com/{Slug}/blob/{Reference}/{part.Path}";

    /// <summary>Reads a library from GitHub: three API requests, then the part files from raw.githubusercontent.com.</summary>
    public static async Task<PartsLibrary> LoadAsync(GitHubClient client, string owner = UnoOwner, string repo = UnoRepo, CancellationToken ct = default)
    {
        var info = await client.GetRepositoryAsync(owner, repo, ct);
        var sha = await client.ResolveCommitAsync(info.Owner, info.Name, info.DefaultBranch, ct);
        var tree = await client.GetTreeAsync(info.Owner, info.Name, sha, ct);
        if (!tree.Files.Any(f => f.Path == ManifestFile))
            throw new GitHubException($"{info.Owner}/{info.Name} is not a parts library: it has no {ManifestFile}.");
        var files = await client.GetTextFilesAsync(info.Owner, info.Name, tree,
            path => path == ManifestFile || s_partFolders.Any(f => path.StartsWith(f, StringComparison.Ordinal)), ct);
        return Parse(info.Owner, info.Name, files, info.DefaultBranch);
    }

    /// <summary>Reads a library from its files, keyed by path from the repository root.</summary>
    public static PartsLibrary Parse(string owner, string repo, IReadOnlyDictionary<string, string> files, string reference = "main")
    {
        files = files.ToDictionary(kv => kv.Key, kv => FactoryFile.Normalize(kv.Value), StringComparer.Ordinal);
        if (!files.TryGetValue(ManifestFile, out var manifestText))
            throw new ArgumentException($"There is no {ManifestFile}.", nameof(files));
        var manifest = ParsedYaml.Parse(manifestText, ManifestFile);
        if (manifest.Error is { } error) throw new FormatException($"{ManifestFile}: {error.Message}");
        var root = manifest.Root;

        var parts = new Dictionary<(PartKind, string), LibraryPart>();
        var packs = new List<PartPack>();
        foreach (var (name, bundle, _) in root.Entries("bundles"))
        {
            var selected = new List<LibraryPart>();
            foreach (var (key, kind) in s_bundleKeys)
            {
                foreach (var partName in bundle.StrList(key))
                {
                    if (!parts.TryGetValue((kind, partName), out var part))
                    {
                        part = ReadPart(kind, partName, files);
                        if (part is null) continue;
                        parts[(kind, partName)] = part;
                    }

                    selected.Add(part);
                }
            }

            packs.Add(new PartPack(name, bundle.Str("x-displayName") ?? Pretty(name), OneLine(bundle.Str("x-description")) ?? "", selected));
        }

        return new PartsLibrary(owner, repo, reference,
            root.Str("displayName") ?? repo,
            OneLine(root.Str("x-description")) ?? "",
            packs,
            parts.Values.OrderBy(p => p.Kind).ThenBy(p => p.Name, StringComparer.Ordinal).ToList(),
            files);
    }

    private static readonly (string Key, PartKind Kind)[] s_bundleKeys =
    [
        ("blueprints", PartKind.Flow), ("workers", PartKind.Worker), ("runners", PartKind.Runner),
        ("scorers", PartKind.Scorer), ("skills", PartKind.Skill), ("automations", PartKind.Automation),
    ];

    /// <summary>"1 flow", "5 workers", "3 machines"…: the words the page uses for each kind.</summary>
    public static string Count(PartKind kind, int n) => kind switch
    {
        PartKind.Flow => n == 1 ? "1 flow" : $"{n} flows",
        PartKind.Worker => n == 1 ? "1 worker" : $"{n} workers",
        PartKind.Runner => n == 1 ? "1 machine" : $"{n} machines",
        PartKind.Scorer => n == 1 ? "1 grader" : $"{n} graders",
        PartKind.Skill => n == 1 ? "1 skill" : $"{n} skills",
        _ => n == 1 ? "1 automation" : $"{n} automations",
    };

    // ---- reading parts ---------------------------------------------------------------------------------------------

    private static LibraryPart? ReadPart(PartKind kind, string name, IReadOnlyDictionary<string, string> files)
    {
        string? Find(params string[] paths) => paths.FirstOrDefault(files.ContainsKey);
        switch (kind)
        {
            case PartKind.Flow:
            {
                var path = Find($"blueprints/{name}.yaml", $"blueprints/{name}.yml", $"blueprints/{name}/blueprint.yaml");
                if (path is null) return null;
                var text = files[path];
                var yaml = ParsedYaml.Parse(text, path).Root;
                // Warp-hosted shared blueprints wrap the graph in "blueprint:"; the spec's examples do not.
                if (yaml.Map("blueprint") is { } inner) yaml = inner;
                var stages = CountStages(yaml);
                var facts = new List<string> { stages == 1 ? "1 stage" : $"{stages} stages" };
                if (yaml.Str("worker") is { } lead) facts.Add($"Led by {lead}");
                return new LibraryPart(kind, name, path, path.EndsWith("/blueprint.yaml", StringComparison.Ordinal) ? $"blueprints/{name}" : null,
                    yaml.Str("description") ?? LeadingComment(text) ?? "", facts);
            }

            case PartKind.Worker:
            {
                var path = Find($"workers/{name}/worker.md");
                if (path is null) return null;
                var front = Front(files[path], path);
                var facts = new List<string>();
                if (RoleWords(front.Str("workerRole")) is { } role) facts.Add(role);
                if (front.Str("runner") is { } runner) facts.Add($"Runs on {runner}");
                return new LibraryPart(kind, name, path, $"workers/{name}", front.Str("description") ?? "", facts);
            }

            case PartKind.Runner:
            {
                var path = Find($"runners/{name}.yaml", $"runners/{name}.yml");
                if (path is null) return null;
                var yaml = ParsedYaml.Parse(files[path], path).Root;
                var facts = new List<string>();
                if (yaml.Map("platform").Str("os") is { } os) facts.Add(os switch { "linux" => "Linux", "macos" => "macOS", "windows" => "Windows", _ => os });
                var cpus = yaml.Map("instanceShape").Number("vcpus");
                var memory = yaml.Map("instanceShape").Number("memoryGb");
                if (cpus is not null && memory is not null) facts.Add($"{cpus} CPUs · {memory} GB");
                if (yaml.Map("capabilities").Bool("computerUse") == true) facts.Add("Has a screen");
                return new LibraryPart(kind, name, path, null, yaml.Str("description") ?? "", facts);
            }

            case PartKind.Scorer:
            {
                var path = Find($"scorers/{name}/scorer.md");
                if (path is null) return null;
                var front = Front(files[path], path);
                var facts = new List<string>();
                var stages = front.StrList("stages");
                if (stages.Count > 0) facts.Add($"Grades {string.Join(", ", stages)}");
                var labels = front.Seq("labels")?.Children.Count ?? 0;
                if (labels > 0) facts.Add($"{labels} grades");
                return new LibraryPart(kind, name, path, $"scorers/{name}", front.Str("description") ?? "", facts);
            }

            case PartKind.Skill:
            {
                var path = Find($"skills/{name}/SKILL.md");
                if (path is null) return null;
                var front = Front(files[path], path);
                var count = files.Keys.Count(k => k.StartsWith($"skills/{name}/", StringComparison.Ordinal));
                return new LibraryPart(kind, name, path, $"skills/{name}", front.Str("description") ?? "",
                    count > 1 ? [$"{count} files"] : []);
            }

            default:
            {
                var path = Find($"automations/{name}/automation.md");
                if (path is null) return null;
                var text = files[path];
                var front = Front(text, path);
                var facts = front.Items("triggers").Select(TriggerWords).Distinct().ToList();
                if (front.Str("stage") is { } stage) facts.Add($"Starts at {stage}");
                else if (front.Str("worker") is { } worker) facts.Add($"Goes to {worker}");
                var body = FrontmatterDocument.Split(text).Body;
                return new LibraryPart(kind, name, path, $"automations/{name}",
                    front.Str("description") ?? FirstSentence(body) ?? front.Str("displayName") ?? "", facts);
            }
        }
    }

    private static YamlNode? Front(string text, string path)
    {
        var doc = FrontmatterDocument.Split(text);
        return doc.HasFrontmatter ? ParsedYaml.Parse(doc.Yaml, path, doc.YamlLineOffset).Root : null;
    }

    private static int CountStages(YamlNode? scope) =>
        scope.Entries("stages").Sum(s => 1 + CountStages(s.Value));

    private static string? RoleWords(string? role) => role?.ToLowerInvariant() switch
    {
        "foreman" or "main" => "Foreman: runs the factory",
        "triage" => "Sorts requests",
        "spec" => "Writes plans",
        "implement" => "Makes the change",
        "review" => "Reviews the work",
        "verify" => "Checks the work",
        null => null,
        _ => null,
    };

    private static string TriggerWords(YamlNode trigger)
    {
        var provider = trigger.Str("provider")?.ToLowerInvariant();
        var ev = trigger.Str("event")?.ToLowerInvariant() ?? "";
        return provider switch
        {
            "schedule" => "On a schedule",
            "github" when ev.Contains("label") => "When an issue is labeled",
            "github" when ev.Contains("pull") => "On a pull request",
            "github" => "On GitHub activity",
            "slack" => "When mentioned in Slack",
            "linear" => "From Linear",
            null => "Started by hand",
            _ => $"From {provider}",
        };
    }

    /// <summary>The first sentence of a file's opening comment.</summary>
    private static string? LeadingComment(string text)
    {
        var lines = new List<string>();
        foreach (var line in text.Split('\n'))
        {
            var t = line.Trim();
            if (!t.StartsWith('#') || t.TrimStart('#').Trim().Length == 0) break;
            lines.Add(t.TrimStart('#').Trim());
        }

        return FirstSentence(string.Join(' ', lines));
    }

    private static string? FirstSentence(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var flat = Whitespace().Replace(text.Trim(), " ");
        var end = SentenceEnd().Match(flat);
        return end.Success ? flat[..(end.Index + 1)] : flat;
    }

    private static string? OneLine(string? text) => string.IsNullOrWhiteSpace(text) ? null : Whitespace().Replace(text.Trim(), " ");

    /// <summary>"app-factory" → "App factory".</summary>
    public static string Pretty(string name)
    {
        var words = name.Replace('-', ' ').Replace('_', ' ').Trim();
        return words.Length == 0 ? name : char.ToUpperInvariant(words[0]) + words[1..];
    }

    [GeneratedRegex(@"^blueprint:[ \t]*\n", RegexOptions.Multiline)]
    private static partial Regex BlueprintKey();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"[.!?](?=\s|$)")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"[ \t]*<slot name=""additional_instructions""[^>]*/>[ \t]*\n?")]
    private static partial Regex Slot();

    // ---- writing a pack out as a factory -----------------------------------------------------------------------------

    /// <summary>
    /// The pack written out as a complete factory: its flow becomes the blueprint and every part is copied in, so it
    /// opens like any other factory and can be changed and saved. A pack without a foreman gets the library's.
    /// </summary>
    public FactoryWorkspace OpenPack(string packName)
    {
        var pack = Packs.FirstOrDefault(p => p.Name == packName) ?? throw new ArgumentException($"There is no pack '{packName}'.", nameof(packName));
        if (pack.Flow is not { } flow) throw new InvalidOperationException($"{pack.Title} has no flow, so it can't be opened on its own.");

        var parts = pack.Parts.ToList();
        var addedForeman = false;
        if (!parts.Any(IsForeman) && Parts.FirstOrDefault(IsForeman) is { } foreman)
        {
            parts.Add(foreman);
            addedForeman = true;
        }

        var foremanName = parts.FirstOrDefault(IsForeman)?.Name;
        var ws = new FactoryWorkspace(pack.Title);
        ws.Add("factory.yaml", FactoryYaml(pack, flow, foremanName));
        foreach (var part in parts.Where(p => p.Kind != PartKind.Flow))
        {
            if (part.Folder is { } folder)
            {
                foreach (var (path, text) in Files.Where(f => f.Key.StartsWith(folder + "/", StringComparison.Ordinal)))
                    ws.Add(path, part.Kind == PartKind.Worker && path == part.Path ? Slot().Replace(text, "") : text);
            }
            else
            {
                ws.Add(part.Path, Files[part.Path]);
            }
        }

        ws.Add("README.md", Readme(pack, addedForeman));
        return ws;
    }

    private bool IsForeman(LibraryPart part) =>
        part.Kind == PartKind.Worker && Front(Files[part.Path], part.Path).Str("workerRole")?.ToLowerInvariant() is "foreman" or "main";

    private string FactoryYaml(PartPack pack, LibraryPart flow, string? foremanName)
    {
        var graph = Files[flow.Path];
        var yaml = ParsedYaml.Parse(graph, flow.Path).Root;
        string[] lines;
        if (yaml.Map("blueprint") is { } inner)
        {
            // A Warp-hosted shared blueprint: keep what is under "blueprint:", without its indent.
            yaml = inner;
            var at = BlueprintKey().Match(graph);
            var under = (at.Success ? graph[(at.Index + at.Length)..] : graph).Split('\n');
            var indent = under.Where(l => l.Trim().Length > 0).Select(l => l.Length - l.TrimStart().Length).DefaultIfEmpty(0).Min();
            lines = under.Select(l => l.Length >= indent ? l[indent..] : l.TrimStart()).ToArray();
        }
        else
        {
            // Drop the opening comment, which explains how to borrow the flow.
            lines = graph.Split('\n').SkipWhile(l => l.TrimStart().StartsWith('#') || l.Trim().Length == 0).ToArray();
        }

        // The root of a blueprint must be led by the foreman (SPEC §5.3). A flow led by another worker is meant to be
        // one stage of a bigger blueprint, so it becomes the only stage of one.
        var body = new StringBuilder();
        var lead = yaml.Str("worker");
        if (foremanName is not null && lead is not null && lead != foremanName)
        {
            body.Append($"  worker: {foremanName}\n  start:\n    to: {flow.Name}\n  stages:\n    {flow.Name}:\n");
            body.Append($"      displayName: {Quote(pack.Title)}\n");
            Indent(body, lines, "      ");
            body.Append("      to: end\n");
        }
        else
        {
            Indent(body, lines, "  ");
        }

        var description = pack.Description.Length > 0 ? pack.Description : flow.Description;
        return $"""
            # {pack.Title}, opened from the parts library {Slug}.
            # Every part is copied into this folder, so you can change any of it.
            schemaVersion: "0.2.0"
            name: {pack.Name}
            description: {Quote(description)}

            # The repository the factory works on. Change it to your app's.
            repositories:
              - owner: your-org
                name: your-app

            workerDefaults:
              model: auto

            scorerDefaults:
              model: auto

            blueprint:

            """ + body.ToString().TrimEnd('\n') + "\n";
    }

    private static void Indent(StringBuilder sb, IEnumerable<string> lines, string indent)
    {
        foreach (var line in string.Join('\n', lines).TrimEnd('\n').Split('\n')) sb.Append(line.Length == 0 ? "\n" : indent + line + "\n");
    }

    private string Readme(PartPack pack, bool addedForeman)
    {
        var sb = new StringBuilder();
        sb.Append($"# {pack.Title}\n\n");
        if (pack.Description.Length > 0) sb.Append(pack.Description).Append("\n\n");
        sb.Append($"Opened from the parts library [{Slug}]({WebUrl}): the \"{pack.Name}\" pack ({pack.Summary}), ");
        sb.Append("with every part copied into this folder so you can see and change it.");
        if (addedForeman) sb.Append(" Every factory needs a foreman to lead it, so the library's foreman is added, with the pack's flow as its only stage.");
        sb.Append("\n\nTo keep it, save a copy to a folder. To borrow the parts instead of copying them, so the factory ");
        sb.Append($"gets the library's updates, add `imports/{SuggestedAlias}.yaml`:\n\n```yaml\n");
        sb.Append(ImportFile([pack.Name]));
        sb.Append("```\n");
        return sb.ToString();
    }

    /// <summary>The <c>imports/uno.yaml</c> file that borrows these packs.</summary>
    public string ImportFile(IEnumerable<string> packNames)
    {
        var sb = new StringBuilder();
        sb.Append($"# Borrow parts from {Title}.\n");
        sb.Append($"source: {Slug}\n");
        sb.Append("bundles:\n");
        foreach (var name in packNames) sb.Append($"  - {name}\n");
        return sb.ToString();
    }

    private static string Quote(string text) =>
        text.Length == 0 ? "\"\"" : "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
