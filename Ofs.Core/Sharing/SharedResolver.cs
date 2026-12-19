using System.Text.RegularExpressions;
using Ofs.Core.Model;
using Ofs.Core.Workspace;
using Ofs.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace Ofs.Core.Sharing;

/// <summary>
/// Resolves shared components (SPEC §4.1, §5.2, §5.3) from the sources the host loaded onto the workspace: selects the
/// parts each import asks for, links local parts to the shared parts they extend, reads shared blueprints into the
/// flow with the factory's overrides applied, and materializes the selected parts nothing extends as <c>@alias/name</c>.
/// </summary>
internal static class SharedResolver
{
    private const string FactoryPath = "factory.yaml";

    public static void Apply(FactoryModel model, List<Diagnostic> d)
    {
        var parts = model.Workspace.Shared;
        var unresolved = model.Extends.Count > 0;

        foreach (var import in model.Imports.Values)
        {
            if (import.Root is null || import.Name is "warp" or "team")
            {
                unresolved = true;
                continue;
            }

            var spec = ImportSpec.Parse(import.Name, import.Root, out var problem);
            var sourceLine = import.LineOfKey("source");
            if (spec is null)
            {
                d.Add(new(Severity.Error, "import-source", problem ?? "The source cannot be read.", import.Path, sourceLine));
                unresolved = true;
                continue;
            }

            if (parts is null || !parts.Keys.TryGetValue(spec.Alias, out var key) || key != spec.CacheKey)
            {
                d.Add(new(Severity.Info, "shared-pending", $"The parts borrowed from {spec.SourceLabel} are not loaded, so they are not shown.", import.Path, sourceLine));
                unresolved = true;
                continue;
            }

            if (parts.Problems.TryGetValue(spec.Alias, out var why) || !parts.Sources.TryGetValue(spec.Alias, out var source))
            {
                d.Add(new(Severity.Warning, "shared-load", $"Could not read the parts borrowed from {spec.SourceLabel}: {why ?? "unknown error"}", import.Path, sourceLine));
                unresolved = true;
                continue;
            }

            var shared = new SharedImport(spec.Alias, spec, source, import);
            Select(shared, d);
            Read(shared, parts, d);
            model.Shared[spec.Alias] = shared;
        }

        var extended = new HashSet<string>(StringComparer.Ordinal);
        LinkBases(model, extended, d);
        ExpandBlueprint(model, d);
        CheckSettings(model, d);
        Materialize(model, extended);

        model.HasUnresolvedShared = unresolved
            || model.Blueprint?.IsOpaque == true
            || model.Workers.Values.Any(w => !w.IsBorrowed && w.Extends is not null && w.Base is null);
    }

    // ---- selecting parts ---------------------------------------------------------------------------------------

    private static void Select(SharedImport s, List<Diagnostic> d)
    {
        var src = s.Source;
        var import = s.File;
        void Add(string kind, string name)
        {
            if (!s.Selected.TryGetValue(kind, out var list)) s.Selected[kind] = list = [];
            if (!list.Contains(name)) list.Add(name);
        }

        var bundleItems = import.Root.Items("bundles").ToList();
        for (var i = 0; i < s.Spec.Bundles.Count; i++)
        {
            var bundle = s.Spec.Bundles[i];
            var line = i < bundleItems.Count ? import.LineOf(bundleItems[i]) : import.LineOfKey("bundles");
            if (src.Manifest is null)
            {
                d.Add(new(Severity.Error, "import-bundle", $"{src.Slug} has no {SharedSource.ManifestFile}, so it has no bundles to borrow.", import.Path, line));
                break;
            }

            if (src.Manifest.Root.Get("bundles").Get(bundle) is not YamlMappingNode)
            {
                var known = src.BundleNames.ToList();
                d.Add(new(Severity.Error, "import-bundle", $"{src.Title} has no bundle named '{bundle}'." +
                    (known.Count > 0 ? $" It has: {string.Join(", ", known)}." : ""), import.Path, line));
                continue;
            }

            foreach (var kind in ImportSpec.Kinds)
            {
                foreach (var name in src.Bundle(bundle, kind) ?? []) Add(kind, name);
            }
        }

        foreach (var (kind, sel) in s.Spec.Selectors)
        {
            foreach (var inc in sel.Include)
            {
                if (IsPattern(inc))
                {
                    foreach (var name in Available(src, kind).Where(n => Matches(inc, n))) Add(kind, name);
                }
                else
                {
                    Add(kind, inc);
                }
            }
        }

        foreach (var (kind, sel) in s.Spec.Selectors)
        {
            if (s.Selected.TryGetValue(kind, out var list)) list.RemoveAll(n => sel.Exclude.Any(x => Matches(x, n)));
        }
    }

    private static bool IsPattern(string s) => s.IndexOfAny(['*', '?']) >= 0;

    private static bool Matches(string pattern, string name) => IsPattern(pattern)
        ? Regex.IsMatch(name, "^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$")
        : pattern == name;

    /// <summary>The names of every part of one kind the source has, for patterns in selectors.</summary>
    private static IEnumerable<string> Available(SharedSource src, string kind)
    {
        foreach (var path in src.Files.Keys)
        {
            var parts = path.Split('/');
            if (parts[0] != kind) continue;
            var name = kind switch
            {
                "workers" when parts.Length == 3 && parts[2] == "worker.md" => parts[1],
                "scorers" when parts.Length == 3 && parts[2] == "scorer.md" => parts[1],
                "automations" when parts.Length == 3 && parts[2] == "automation.md" => parts[1],
                "blueprints" when parts.Length == 3 && parts[2] == "blueprint.yaml" => parts[1],
                "blueprints" or "runners" or "settings" or "routers" when parts.Length == 2 && IsYaml(parts[1]) => Stem(parts[1]),
                "skills" when parts.Length >= 3 && parts[^1] == "SKILL.md" => string.Join('/', parts[1..^1]),
                _ => null,
            };
            if (name is not null) yield return name;
        }
    }

    private static bool IsYaml(string file) => file.EndsWith(".yaml", StringComparison.Ordinal) || file.EndsWith(".yml", StringComparison.Ordinal);

    private static string Stem(string file) => file[..file.LastIndexOf('.')];

    /// <summary>Where a part lives in its source, as the file that defines it and the folder that holds its other files.</summary>
    private static (string? File, string? Folder) Locate(SharedSource src, string kind, string name)
    {
        string? Find(params string[] paths) => paths.FirstOrDefault(src.Files.ContainsKey);
        return kind switch
        {
            "workers" => (Find($"workers/{name}/worker.md"), $"workers/{name}/"),
            "scorers" => (Find($"scorers/{name}/scorer.md"), $"scorers/{name}/"),
            "automations" => (Find($"automations/{name}/automation.md"), $"automations/{name}/"),
            "skills" => (Find($"skills/{name}/SKILL.md"), $"skills/{name}/"),
            "blueprints" => Find($"blueprints/{name}.yaml", $"blueprints/{name}.yml") is { } f ? (f, null)
                : (Find($"blueprints/{name}/blueprint.yaml"), $"blueprints/{name}/"),
            _ => (Find($"{kind}/{name}.yaml", $"{kind}/{name}.yml"), null),
        };
    }

    private static string Expected(string kind, string name) => kind switch
    {
        "workers" => $"workers/{name}/worker.md",
        "scorers" => $"scorers/{name}/scorer.md",
        "automations" => $"automations/{name}/automation.md",
        "skills" => $"skills/{name}/SKILL.md",
        _ => $"{kind}/{name}.yaml",
    };

    private static string Singular(string kind) => kind switch
    {
        "blueprints" => "blueprint",
        "workers" => "worker",
        "settings" => "settings block",
        "runners" => "runner",
        "automations" => "automation",
        "scorers" => "scorer",
        "routers" => "router",
        _ => "skill",
    };

    // ---- reading parts -----------------------------------------------------------------------------------------

    private static void Read(SharedImport s, SharedParts parts, List<Diagnostic> d)
    {
        var import = s.File;
        foreach (var (kind, names) in s.Selected)
        {
            var line = import.Root.Has(kind) ? import.LineOfKey(kind) : import.Root.Has("bundles") ? import.LineOfKey("bundles") : 1;
            foreach (var name in names)
            {
                var (file, folder) = Locate(s.Source, kind, name);
                if (file is null)
                {
                    d.Add(new(Severity.Error, "shared-missing", $"The {Singular(kind)} '{name}' is selected from {s.Title}, but {s.Source.Slug} has no {Expected(kind, name)}.",
                        import.Path, line));
                    continue;
                }

                foreach (var path in s.Source.Files.Keys.Where(p => p == file || (folder is not null && p.StartsWith(folder, StringComparison.Ordinal))))
                {
                    if (parts.File(s.Alias, path) is { } f && !s.Files.Contains(f)) s.Files.Add(f);
                }

                ReadPart(s, parts, kind, name, file, d);
            }
        }

        // A shared worker can extend another worker of the same source by its plain name.
        foreach (var w in s.Workers.Values.ToList()) LinkSourceWorker(s, parts, w, [w.Name], d);
    }

    private static Resource? ReadPart(SharedImport s, SharedParts parts, string kind, string name, string path, List<Diagnostic> d)
    {
        var file = parts.File(s.Alias, path)!;
        // Shared blueprints are not one of a factory's file kinds, so they are parsed here.
        var (yaml, body) = kind == "blueprints" ? (ParsedYaml.Parse(file.Text, file.Path), null) : FactoryAnalyzer.Parse(file, d);
        if (kind == "blueprints" && yaml?.Error is { } error) d.Add(error);
        var id = $"@{s.Alias}/{name}";
        switch (kind)
        {
            case "workers":
                return s.Workers[name] = new WorkerModel(file, yaml, body) { Name = id };
            case "runners":
                return s.Runners[name] = new RunnerModel(file, yaml, body) { Name = id };
            case "automations":
                return s.Automations[name] = new AutomationModel(file, yaml, body) { Name = id };
            case "scorers":
                return s.Scorers[name] = new ScorerModel(file, yaml, body);
            case "skills":
                return s.Skills[name] = new SkillModel(file, yaml, body);
            case "blueprints" when yaml?.Root is YamlMappingNode root:
                // Warp-hosted shared blueprints wrap the graph in "blueprint:"; the spec's examples do not.
                var graph = !root.Has("stages") && root.Map("blueprint") is { } inner ? inner : root;
                s.Blueprints[name] = new BorrowedBlueprint(name, file, yaml, graph);
                return null;
            default:
                return null;
        }
    }

    private static void LinkSourceWorker(SharedImport s, SharedParts parts, WorkerModel w, HashSet<string> chain, List<Diagnostic> d)
    {
        if (w.Base is not null || w.Root.Get("extends").AsString() is not { } ext || ext.Contains('/')) return;
        if (!s.Workers.TryGetValue(ext, out var baseWorker))
        {
            if (Locate(s.Source, "workers", ext).File is not { } path) return;
            baseWorker = (WorkerModel)ReadPart(s, parts, "workers", ext, path, d)!;
        }

        if (!chain.Add(baseWorker.Name))
        {
            d.Add(new(Severity.Error, "extends-cycle", $"Worker '{w.ShortName}' in {s.Title} extends itself through '{ext}'. Extends chains must not loop.", w.Path, w.LineOfKey("extends")));
            return;
        }

        LinkSourceWorker(s, parts, baseWorker, chain, d);
        w.Base = baseWorker;
    }

    // ---- extends ----------------------------------------------------------------------------------------------

    /// <summary>Links each local part that extends or overrides a shared part to that part.</summary>
    private static void LinkBases(FactoryModel model, HashSet<string> extended, List<Diagnostic> d)
    {
        foreach (var w in model.Workers.Values) Link(model, w, "workers", s => s.Workers, extended, d);
        foreach (var r in model.Runners.Values) Link(model, r, "runners", s => s.Runners, extended, d);
        foreach (var a in model.Automations) Link(model, a, "automations", s => s.Automations, extended, d);
        foreach (var sc in model.Scorers) Link(model, sc, "scorers", s => s.Scorers, extended, d, sc.Slug);
    }

    private static void Link<T>(FactoryModel model, Resource r, string kind, Func<SharedImport, IReadOnlyDictionary<string, T>> parts,
        HashSet<string> extended, List<Diagnostic> d, string? identity = null) where T : Resource
    {
        if (r.IsBorrowed) return;
        identity ??= r.Name;
        string? reference;
        var isOverride = identity.StartsWith('@');
        if (isOverride) reference = identity[1..];
        else if (r.Root.Get("extends").AsString() is { } ext) reference = ext;
        else return;

        var slash = reference.IndexOf('/');
        if (slash <= 0) return;
        var alias = reference[..slash];
        var name = reference[(slash + 1)..];
        var at = name.LastIndexOf('@');
        if (at > 0) name = name[..at];
        var line = isOverride ? 1 : r.LineOfKey("extends");

        if (!model.Shared.TryGetValue(alias, out var shared))
        {
            if (alias != "warp" && !model.Imports.ContainsKey(alias))
                d.Add(new(Severity.Error, "import-missing", $"'{reference}' refers to import alias '{alias}', but imports/{alias}.yaml does not exist.", r.Path, line));
            return;
        }

        if (!shared.IsSelected(kind, name) || !parts(shared).TryGetValue(name, out var basePart))
        {
            var exists = Locate(shared.Source, kind, name).File is not null;
            d.Add(new(Severity.Error, "shared-unselected", exists
                ? $"'{alias}/{name}' is in {shared.Title}, but imports/{alias}.yaml does not select it. Add it to a bundle or to {kind}.include."
                : $"{shared.Title} has no {Singular(kind)} named '{name}'.", r.Path, line));
            return;
        }

        r.Base = basePart;
        extended.Add($"{kind}:{alias}/{name}");
    }

    private static void CheckSettings(FactoryModel model, List<Diagnostic> d)
    {
        foreach (var ext in model.Extends)
        {
            var slash = ext.IndexOf('/');
            if (slash <= 0 || !model.Shared.TryGetValue(ext[..slash], out var shared)) continue;
            var name = ext[(slash + 1)..];
            if (!shared.IsSelected("settings", name))
                d.Add(new(Severity.Error, "shared-unselected", $"extends '{ext}', but imports/{shared.Alias}.yaml does not select the settings block '{name}'.",
                    FactoryPath, model.Root.KeyNode("extends") is { } k ? model.FactoryYaml!.LineOf(k) : 1));
        }
    }

    // ---- blueprints -------------------------------------------------------------------------------------------

    private static void ExpandBlueprint(FactoryModel model, List<Diagnostic> d)
    {
        var bp = model.Blueprint;
        if (bp is null) return;
        var seen = new HashSet<string>(StringComparer.Ordinal);

        if (bp.Root.Extends is not null && model.Root.Map("blueprint") is { } overlay)
        {
            var found = FindBlueprint(model, bp.Root, overlay.Get("extends"), FactoryPath, model.FactoryYaml!, d);
            if (found is { } f)
            {
                foreach (var k in new[] { "worker", "start", "stages" }.Where(overlay.Has))
                    d.Add(new(Severity.Error, "blueprint-extends", $"The blueprint extends '{bp.Root.Extends}', so it must not also set '{k}': the shared flow supplies it (SPEC §5.3).",
                        FactoryPath, model.FactoryYaml!.LineOf(overlay.KeyNode(k)!)));

                var root = new BlueprintScope(null, null, ["blueprint"]) { Extends = bp.Root.Extends };
                BlueprintModel.ReadBorrowed(f.Blueprint.Yaml, f.Blueprint.Graph, root, f.Blueprint.File.Path, f.Alias);
                ApplyOverrides(model, root, overlay, model.FactoryYaml!, FactoryPath, f.Alias, d);
                seen.Add($"{f.Alias}/{f.Blueprint.Name}");
                model.Blueprint = bp = new BlueprintModel(root);
            }
        }

        // Imported scope stages, including ones inside borrowed graphs.
        for (var pass = 0; pass < 8; pass++)
        {
            var pending = bp.AllStages().Where(s => s.Kind == StageKind.Imported && s.Nested is null && s.Node is not null && !s.ExpandFailed).ToList();
            if (pending.Count == 0) break;
            foreach (var st in pending)
            {
                var yaml = st.Scope.Yaml ?? model.FactoryYaml!;
                var found = FindBlueprint(model, st.Scope, st.Node!.Get("extends"), st.File, yaml, d);
                if (found is not { } f)
                {
                    st.ExpandFailed = true;
                    continue;
                }

                var key = $"{f.Alias}/{f.Blueprint.Name}";
                if (st.Scope.Ancestry().Any(a => a.Owner?.ImportKey == key) || (st.Scope.Parent is null && seen.Contains(key) && st.Scope.IsBorrowed))
                {
                    d.Add(new(Severity.Error, "extends-cycle", $"Stage '{st.Name}' extends '{key}', which is already being expanded around it. Extends chains must not loop (SPEC §5.3).", st.File, st.Line));
                    st.ExpandFailed = true;
                    continue;
                }

                foreach (var k in new[] { "worker", "prompt", "start", "stages" }.Where(st.Node.Has))
                    d.Add(new(Severity.Error, "blueprint-extends", $"Stage '{st.Name}' extends '{st.Extends}', so it must not also set '{k}': the shared flow supplies it (SPEC §5.3).",
                        st.File, yaml.LineOf(st.Node.KeyNode(k)!)));

                var nested = new BlueprintScope(st, st.Scope, st.Path) { Extends = st.Extends };
                BlueprintModel.ReadBorrowed(f.Blueprint.Yaml, f.Blueprint.Graph, nested, f.Blueprint.File.Path, f.Alias);
                st.Nested = nested;
                st.ImportKey = key;
                ApplyOverrides(model, nested, st.Node!, yaml, st.File, f.Alias, d);
            }
        }
    }

    private readonly record struct Found(string Alias, BorrowedBlueprint Blueprint);

    /// <summary>The shared blueprint an <c>extends</c> names, or null (reporting why) when it cannot be read.</summary>
    private static Found? FindBlueprint(FactoryModel model, BlueprintScope from, YamlNode? extends, string file, ParsedYaml yaml, List<Diagnostic> d)
    {
        if (extends.AsString() is not { } reference) return null;
        var line = extends is null ? 1 : yaml.LineOf(extends);
        string alias, name;
        var slash = reference.IndexOf('/');
        if (slash < 0)
        {
            // Inside a shared source, a plain name is another blueprint of the same source.
            if (from.BorrowedFrom is not { } own) return null;
            alias = own;
            name = reference;
        }
        else
        {
            alias = reference[..slash];
            name = reference[(slash + 1)..];
        }

        var at = name.LastIndexOf('@');
        if (at > 0) name = name[..at];

        if (!model.Shared.TryGetValue(alias, out var shared))
        {
            if (alias != "warp" && !model.Imports.ContainsKey(alias))
                d.Add(new(Severity.Error, "import-missing", $"extends '{reference}' refers to import alias '{alias}', but imports/{alias}.yaml does not exist.", file, line));
            return null;
        }

        if (shared.Blueprints.TryGetValue(name, out var bp) && (slash < 0 || shared.IsSelected("blueprints", name))) return new Found(alias, bp);

        var (path, _) = Locate(shared.Source, "blueprints", name);
        if (path is not null && slash < 0 && model.Workspace.Shared is { } parts)
        {
            ReadPart(shared, parts, "blueprints", name, path, d);
            if (parts.File(alias, path) is { } f && !shared.Files.Contains(f)) shared.Files.Add(f);
            if (shared.Blueprints.TryGetValue(name, out bp)) return new Found(alias, bp);
        }

        d.Add(new(Severity.Error, "shared-unselected", path is not null
            ? $"'{alias}/{name}' is in {shared.Title}, but imports/{alias}.yaml does not select it. Add it to a bundle or to blueprints.include."
            : $"{shared.Title} has no blueprint named '{name}'.", file, line));
        return null;
    }

    /// <summary>
    /// Applies an extension's customizations to the borrowed graph (SPEC §5.3): <c>workers</c>, <c>staffing</c>,
    /// <c>params</c> and <c>gateOverrides</c>, and turns the graph's plain worker names into <c>alias/name</c>.
    /// </summary>
    private static void ApplyOverrides(FactoryModel model, BlueprintScope root, YamlMappingNode overlay, ParsedYaml yaml, string file, string alias,
        List<Diagnostic> d)
    {
        // The graph of this extends only: nested inline scopes, not other imported scopes inside it.
        var scopes = new List<BlueprintScope>();
        var queue = new Queue<BlueprintScope>([root]);
        while (queue.Count > 0)
        {
            var s = queue.Dequeue();
            scopes.Add(s);
            foreach (var st in s.Stages.Where(st => st.Kind == StageKind.Scope && st.Nested is not null)) queue.Enqueue(st.Nested!);
        }

        var stages = scopes.SelectMany(s => s.Stages).ToDictionary(s => s.Name, StringComparer.Ordinal);
        int Line(YamlNode n) => yaml.LineOf(n);

        var replace = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (shared, value, key) in overlay.Entries("workers"))
        {
            if (value.AsString() is not { } local) continue;
            replace[shared] = local;
            var worker = model.Workers.GetValueOrDefault(local);
            if (worker is null)
                d.Add(new(Severity.Error, "worker-missing", $"workers swaps '{shared}' for '{local}', which is not a worker in workers/.", file, Line(key)));
            else if (worker.Root.Get("extends").AsString() is not { } ext || ext.Split('@')[0] != $"{alias}/{shared}")
                d.Add(new(Severity.Warning, "worker-swap", $"workers swaps '{shared}' for '{local}', so '{local}' should extend '{alias}/{shared}' (SPEC §5.3).", file, Line(key)));
        }

        string? FromGraph(string? name, BlueprintStage? stage)
        {
            if (name is null || name.Contains('/')) return name;
            if (replace.TryGetValue(name, out var local))
            {
                if (stage is not null) stage.SharedWorker = $"{alias}/{name}";
                return local;
            }

            return $"{alias}/{name}";
        }

        string Staffed(string value) =>
            value.StartsWith(alias + "/", StringComparison.Ordinal) && replace.TryGetValue(value[(alias.Length + 1)..], out var local) ? local : value;

        var staffing = overlay.Entries("staffing").Where(e => e.Value.AsString() is not null).ToDictionary(e => e.Key, e => (Value: e.Value.AsString()!, e.KeyNode), StringComparer.Ordinal);
        foreach (var (name, (_, key)) in staffing)
        {
            if (name != "foreman" && !stages.ContainsKey(name))
                d.Add(new(Severity.Error, "override-stage", $"staffing names stage '{name}', which the borrowed flow does not have.", file, Line(key)));
        }

        foreach (var scope in scopes)
            scope.Worker = scope == root && staffing.TryGetValue("foreman", out var lead) ? Staffed(lead.Value) : FromGraph(scope.Worker, null);

        foreach (var st in scopes.SelectMany(s => s.Stages))
        {
            if (staffing.TryGetValue(st.Name, out var s))
            {
                st.Worker = Staffed(s.Value);
                st.Changes.Add($"Done by {st.Worker}, set in this factory");
                if (st.Kind == StageKind.Scope && st.Nested is not null) st.Nested.Worker = st.Worker;
            }
            else
            {
                st.Worker = FromGraph(st.Worker, st);
            }
        }

        if (staffing.TryGetValue("foreman", out var f) && root.Owner is { } owner)
            owner.Changes.Add($"Led by {Staffed(f.Value)}, set in this factory");

        foreach (var (name, value, key) in overlay.Entries("params"))
        {
            if (!stages.TryGetValue(name, out var st))
            {
                d.Add(new(Severity.Error, "override-stage", $"params names stage '{name}', which the borrowed flow does not have.", file, Line(key)));
                continue;
            }

            var keys = value.Entries().Select(e => e.Key).ToList();
            if (keys.Count > 0) st.Changes.Add($"Fills in {string.Join(", ", keys)} in this factory");
        }

        foreach (var (name, value, key) in overlay.Entries("gateOverrides"))
        {
            if (!stages.TryGetValue(name, out var st))
            {
                d.Add(new(Severity.Error, "override-stage", $"gateOverrides names stage '{name}', which the borrowed flow does not have.", file, Line(key)));
                continue;
            }

            foreach (var (gate, patch, gateKey) in value.Entries())
            {
                var i = st.Gates.FindIndex(g => g.Name == gate);
                if (patch.IsExplicitNull())
                {
                    if (i < 0)
                    {
                        d.Add(new(Severity.Warning, "override-gate", $"gateOverrides removes gate '{gate}', but stage '{name}' has no such gate.", file, Line(gateKey)));
                        continue;
                    }

                    st.Gates.RemoveAt(i);
                    st.Changes.Add($"Gate '{gate}' removed in this factory");
                }
                else if (patch is YamlMappingNode m)
                {
                    string? Field(string k, string? old) => m.Get(k) is { } n ? (n.AsString() is { Length: > 0 } v ? v : null) : old;
                    if (i >= 0)
                    {
                        var old = st.Gates[i];
                        st.Gates[i] = old with { When = Field("when", old.When), Prompt = Field("prompt", old.Prompt), Outputs = Field("outputs", old.Outputs) };
                        st.Changes.Add($"Gate '{gate}' changed in this factory");
                    }
                    else if (m.Str("prompt") is not null && m.Str("outputs") is not null)
                    {
                        st.Gates.Add(new BlueprintGate(gate, m.Str("when"), m.Str("prompt"), m.Str("outputs"), st.Line));
                        st.Changes.Add($"Gate '{gate}' added in this factory");
                    }
                    else
                    {
                        d.Add(new(Severity.Error, "override-gate", $"To add gate '{gate}' to stage '{name}', give both prompt and outputs.", file, Line(gateKey)));
                    }
                }
            }
        }
    }

    // ---- materializing ----------------------------------------------------------------------------------------

    /// <summary>
    /// Adds each selected worker, runner, scorer and automation as <c>@alias/name</c> unless a local part extends it
    /// (and nothing names it directly) or overrides it in place; exposes selected skills (SPEC §4.1).
    /// </summary>
    private static void Materialize(FactoryModel model, HashSet<string> extended)
    {
        if (model.Shared.Count == 0) return;

        var direct = new HashSet<string>(StringComparer.Ordinal);
        void Ref(string? r)
        {
            if (r is not null && r.Contains('/')) direct.Add(r);
        }

        if (model.Blueprint is { } bp)
        {
            foreach (var s in bp.AllScopes()) Ref(s.Worker);
            foreach (var st in bp.AllStages()) Ref(st.Worker);
        }

        foreach (var a in model.Automations)
        {
            Ref(a.Worker);
            Ref(a.Root.Str("runner"));
        }

        foreach (var s in model.Scorers) foreach (var w in s.Workers) Ref(w);
        foreach (var b in model.Benchmarks) Ref(b.Root.Str("worker"));
        Ref(model.WorkerDefaults.Str("runner"));
        Ref(model.ScorerDefaults.Str("runner"));

        bool Wanted(string kind, string alias, string name) => !extended.Contains($"{kind}:{alias}/{name}") || direct.Contains($"{alias}/{name}");

        foreach (var (alias, s) in model.Shared)
        {
            foreach (var name in s.Selected.GetValueOrDefault("workers") ?? [])
            {
                var id = $"@{alias}/{name}";
                if (s.Workers.TryGetValue(name, out var w) && !model.Workers.ContainsKey(id) && Wanted("workers", alias, name)) model.Workers[id] = w;
            }
        }

        // Runners after workers, so the runners borrowed workers name count as named directly.
        foreach (var w in model.Workers.Values) Ref(w.Runner);
        foreach (var (alias, s) in model.Shared)
        {
            foreach (var name in s.Selected.GetValueOrDefault("runners") ?? [])
            {
                var id = $"@{alias}/{name}";
                if (s.Runners.TryGetValue(name, out var r) && !model.Runners.ContainsKey(id) && Wanted("runners", alias, name)) model.Runners[id] = r;
            }

            foreach (var name in s.Selected.GetValueOrDefault("scorers") ?? [])
            {
                var id = $"@{alias}/{name}";
                if (s.Scorers.TryGetValue(name, out var sc) && !model.Scorers.Any(x => x.Slug == id) && Wanted("scorers", alias, name)) model.Scorers.Add(sc);
            }

            foreach (var name in s.Selected.GetValueOrDefault("automations") ?? [])
            {
                var id = $"@{alias}/{name}";
                if (s.Automations.TryGetValue(name, out var a) && !model.Automations.Any(x => x.Name == id) && Wanted("automations", alias, name)) model.Automations.Add(a);
            }

            foreach (var name in s.Selected.GetValueOrDefault("skills") ?? [])
            {
                if (s.Skills.TryGetValue(name, out var sk)) model.Skills.Add(sk);
            }
        }
    }
}
