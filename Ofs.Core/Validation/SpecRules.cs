using Ofs.Core.Model;
using Ofs.Core.Workspace;
using Ofs.Core.Yaml;
using YamlDotNet.RepresentationModel;

namespace Ofs.Core.Validation;

/// <summary>Cross-file invariants and execution rules from SPEC.md that JSON Schema cannot express.</summary>
public static class SpecRules
{
    private static readonly string[] s_reserved = ["start", "end", "foreman"];

    public static void Check(FactoryModel model, List<Diagnostic> d)
    {
        if (model.FactoryYaml?.Root is null) return;
        CheckFactory(model, d);
        CheckWorkers(model, d);
        CheckBlueprint(model, d);
        CheckAutomations(model, d);
        CheckScorers(model, d);
        CheckBenchmarks(model, d);
        CheckImports(model, d);
        CheckSkills(model, d);
    }

    private const string FactoryPath = "factory.yaml";

    private static int Line(FactoryModel m, YamlNode? n) => n is null ? 1 : m.FactoryYaml!.LineOf(n);

    private static void CheckFactory(FactoryModel m, List<Diagnostic> d)
    {
        var root = m.Root!;
        if (m.CodeForges.Count > 1)
        {
            foreach (var repo in m.Repositories.Where(r => r.CodeForge is null))
            {
                d.Add(new(Severity.Error, "repo-forge", $"Repository {repo.Slug} must declare codeForge because the Factory lists more than one code forge (SPEC §5.1).", FactoryPath, repo.Line));
            }
        }
        else if (m.CodeForges.Count == 1)
        {
            foreach (var repo in m.Repositories.Where(r => r.CodeForge is not null && !string.Equals(r.CodeForge, m.CodeForges[0], StringComparison.OrdinalIgnoreCase)))
            {
                d.Add(new(Severity.Warning, "repo-forge", $"Repository {repo.Slug} uses codeForge '{repo.CodeForge}', which is not listed in codeForges.", FactoryPath, repo.Line));
            }
        }

        if (root.Has("agentDefaults") && !root.Has("workerDefaults"))
        {
            d.Add(new(Severity.Info, "deprecated", "agentDefaults is a deprecated alias of workerDefaults.", FactoryPath, Line(m, root.KeyNode("agentDefaults"))));
        }

        if (m.WorkerDefaults.Str("runner") is { } runner && !m.RunnerExists(runner))
        {
            d.Add(new(Severity.Error, "runner-missing", $"{m.WorkerDefaultsKey}.runner '{runner}' does not match runners/{runner}.yaml or an imported runner.", FactoryPath, Line(m, m.WorkerDefaults.Get("runner"))));
        }

        if (m.ScorerDefaults.Str("runner") is { } sr && !m.RunnerExists(sr))
        {
            d.Add(new(Severity.Error, "runner-missing", $"scorerDefaults.runner '{sr}' does not match runners/{sr}.yaml or an imported runner.", FactoryPath, Line(m, m.ScorerDefaults.Get("runner"))));
        }

        if (m.WorkerDefaults is null && m.Extends.Count == 0 && m.Workers.Values.Any(w => w.Model is null && w.Harness is null && w.Extends is null))
        {
            var names = string.Join(", ", m.Workers.Values.Where(w => w.Model is null && w.Harness is null && w.Extends is null).Select(w => w.Name));
            d.Add(new(Severity.Warning, "no-model", $"No workerDefaults model or harness, and these workers declare neither: {names}.", FactoryPath, 1));
        }

        foreach (var ext in m.Extends)
        {
            var alias = ext.Split('/')[0];
            if (!m.Imports.ContainsKey(alias))
                d.Add(new(Severity.Error, "import-missing", $"extends '{ext}' refers to import alias '{alias}', but imports/{alias}.yaml does not exist.", FactoryPath, Line(m, root.Get("extends"))));
        }
    }

    private static void CheckWorkers(FactoryModel m, List<Diagnostic> d)
    {
        // Workers can come from shared components: an extended blueprint (warp/core supplies its foreman and workers),
        // shared workers, or imports (SPEC §5.2: "after resolving any shared components"). Borrowed parts OFS Studio
        // has read count like local ones; when some could not be read, the foreman may be among them.
        var hasShared = m.HasUnresolvedShared;
        var foremen = m.Foremen.ToList();
        if (m.Workers.Count == 0 && !hasShared)
        {
            d.Add(new(Severity.Error, "no-workers", "A Factory must have at least one worker (workers/<name>/worker.md) (SPEC §5.2).", FactoryPath, 1));
        }
        else if (foremen.Count == 0)
        {
            d.Add(new(hasShared ? Severity.Info : Severity.Error, "foreman",
                hasShared
                    ? "No local worker declares workerRole: foreman; the foreman comes from a shared component."
                    : "Exactly one worker must declare workerRole: foreman (SPEC §5.2).", FactoryPath, 1));
        }
        else if (foremen.Count > 1)
        {
            foreach (var f in foremen)
                d.Add(new(Severity.Error, "foreman", $"Only one worker may be the foreman; found {foremen.Count} ({string.Join(", ", foremen.Select(x => x.Name))}).", f.Path, f.LineOfKey("workerRole")));
        }

        foreach (var w in m.Workers.Values.Where(w => !w.IsBorrowed))
        {
            if (w.Root.Str("runner") is { } r && !m.RunnerExists(r))
                d.Add(new(Severity.Error, "runner-missing", $"runner '{r}' does not match runners/{r}.yaml or an imported runner (SPEC §5.2).", w.Path, w.LineOfKey("runner")));

            if (w.SpawnableBy is { } sb)
            {
                if (m.Blueprint is not null)
                    d.Add(new(Severity.Error, "spawnable-blueprint", "spawnableBy must not be declared when factory.yaml defines a blueprint; the blueprint graph decides spawning.", w.Path, w.LineOfKey("spawnableBy")));
                foreach (var name in sb.Where(n => !m.Workers.ContainsKey(n)))
                    d.Add(new(Severity.Error, "worker-missing", $"spawnableBy lists '{name}', which is not a worker in workers/.", w.Path, w.LineOfKey("spawnableBy")));
            }

            CheckRequiredRepos(m, w.Root, w, d);
        }
    }

    private static void CheckRequiredRepos(FactoryModel m, YamlNode? root, Resource r, List<Diagnostic> d)
    {
        foreach (var repo in root.Items("requiredRepos"))
        {
            var owner = repo.Str("owner");
            var name = repo.Str("name");
            var forge = repo.Str("codeForge");
            var matches = m.Repositories.Where(x => x.Owner == owner && x.Name == name && (forge is null || string.Equals(x.CodeForge ?? m.CodeForges.FirstOrDefault(), forge, StringComparison.OrdinalIgnoreCase))).ToList();
            if (matches.Count == 0)
                d.Add(new(Severity.Error, "repo-missing", $"requiredRepos entry {owner}/{name} is not declared in factory.yaml repositories (SPEC §5.1).", r.Path, r.LineOf(repo)));
            else if (forge is null && matches.Select(x => x.CodeForge).Distinct().Count() > 1)
                d.Add(new(Severity.Error, "repo-ambiguous", $"{owner}/{name} exists on several code forges; specify codeForge.", r.Path, r.LineOf(repo)));
        }
    }

    private static void CheckBlueprint(FactoryModel m, List<Diagnostic> d)
    {
        var bp = m.Blueprint;
        if (bp is null) return;
        var root = bp.Root;

        if (root.IsOpaque)
        {
            d.Add(new(Severity.Info, "blueprint-shared", $"The blueprint extends '{root.Extends}'. Shared components are resolved by the runtime; the imported graph is not shown.", FactoryPath, Line(m, m.Root.Get("blueprint"))));
        }
        else if (root.Worker is { } rw)
        {
            var bpNode = m.Root.Get("blueprint");
            var line = Line(m, bpNode.Get("staffing").Get("foreman") ?? bpNode.Get("worker") ?? bpNode);
            var w = m.FindWorker(rw);
            if (w is not null && !w.IsForeman)
                d.Add(new(Severity.Error, "blueprint-root", $"The root scope's worker '{rw}' must be the Factory's foreman (SPEC §5.3).", FactoryPath, line));
            else if (w is null && !m.IsUncheckedSharedReference(rw))
                d.Add(new(Severity.Error, "worker-missing", $"Blueprint worker '{rw}' is not a worker in workers/ or an imported worker.", FactoryPath, line));
            else if (w is null && m.Foreman is { } foreman && !m.IsSharedReference(rw))
                d.Add(new(Severity.Error, "blueprint-root", $"The root scope's worker must be the foreman '{foreman.Name}'.", FactoryPath, line));
        }

        // Globally unique stage names (SPEC §5.3).
        var seen = new Dictionary<string, BlueprintStage>(StringComparer.Ordinal);
        foreach (var st in bp.AllStages())
        {
            if (seen.TryGetValue(st.Name, out var first) && first != st)
                d.Add(new(Severity.Error, "stage-duplicate", $"Stage name '{st.Name}' is already used in scope '{first.Scope.Title}'" +
                    (st.IsBorrowed || first.IsBorrowed ? " (including the stages borrowed from shared flows)" : "") +
                    ". Stage names must be unique across the whole blueprint.", st.File, st.Line));
            else
                seen[st.Name] = st;
            if (s_reserved.Contains(st.Name))
                d.Add(new(Severity.Error, "stage-reserved", $"'{st.Name}' is a reserved name and cannot be used for a stage.", st.File, st.Line));
        }

        foreach (var scope in bp.AllScopes())
        {
            if (scope.IsOpaque) continue;
            CheckScope(m, scope, d);
        }

        // Worker containment must be acyclic and the foreman cannot be staffed inside a nested scope.
        var rootWorker = root.Worker;
        foreach (var scope in bp.AllScopes().Where(s => s.Owner is not null))
        {
            var chain = scope.Ancestry().Select(s => s.Worker).Where(w => w is not null).ToList();
            foreach (var st in scope.Stages.Where(s => s.Kind == StageKind.Scope && s.Nested?.Worker is not null))
            {
                if (chain.Contains(st.Nested!.Worker))
                    d.Add(new(Severity.Error, "containment-cycle", $"Scope '{st.Name}' is staffed by '{st.Nested.Worker}', which already drives an enclosing scope. Worker containment must be acyclic.", st.File, st.Line));
            }

            foreach (var st in scope.Stages.Where(s => s.Worker == rootWorker && rootWorker is not null))
                d.Add(new(Severity.Error, "foreman-nested", $"Stage '{st.Name}' staffs the root foreman inside nested scope '{scope.Title}'; the foreman must not be staffed in a nested scope.", st.File, st.Line));
            if (scope.Worker == rootWorker && rootWorker is not null)
                d.Add(new(Severity.Error, "foreman-nested", $"Nested scope '{scope.Title}' is driven by the root foreman; use another worker for nested scopes.", scope.Owner!.File, scope.Owner!.Line));
        }
    }

    private static void CheckScope(FactoryModel m, BlueprintScope scope, List<Diagnostic> d)
    {
        var where = scope.Owner is null ? "the root scope" : $"scope '{scope.Owner.Name}'";
        var file = scope.File;
        var startLine = scope.StartLine == 0 ? scope.Owner?.Line ?? 1 : scope.StartLine;

        foreach (var e in scope.StartEdges)
        {
            if (e.Target == "end")
                d.Add(new(Severity.Error, "start-end", $"start.to in {where} cannot target 'end' (SPEC §5.3).", file, e.Line));
            else if (scope.Find(e.Target) is null)
                d.Add(new(Severity.Error, "edge-target", $"start.to targets '{e.Target}', which is not a stage of {where}.", file, e.Line));
        }

        foreach (var st in scope.Stages)
        {
            if (st.Kind == StageKind.Leaf || st.Kind == StageKind.Scope)
            {
                if (st.Worker is { } w && !m.WorkerExists(w))
                    d.Add(new(Severity.Error, "worker-missing", $"Stage '{st.Name}' is staffed by '{w}', which is not a worker in workers/ or an imported worker.", file, st.Line));
            }

            if (st.PromptFile is { } pf && !(st.BorrowedFrom is { } alias ? m.Workspace.Shared?.File(alias, pf) is not null : m.Workspace.Contains(pf)))
                d.Add(new(Severity.Error, "prompt-file", $"Stage '{st.Name}' prompt file '{pf}' does not exist in the Factory tree.", file, st.Line));

            foreach (var e in st.Edges)
            {
                if (e.Target != "end" && scope.Find(e.Target) is null)
                {
                    var elsewhere = m.Blueprint!.FindStage(e.Target) is { } other
                        ? $" '{e.Target}' is in scope '{other.Scope.Title}'; edges can only target sibling stages or 'end'."
                        : "";
                    d.Add(new(Severity.Error, "edge-target", $"Stage '{st.Name}' transitions to '{e.Target}', which is not a sibling stage or 'end'.{elsewhere}", file, e.Line));
                }
            }

            foreach (var e in st.Edges.Where(e => e.IsConditional && e.When is not null))
            {
                foreach (var g in st.Gates)
                {
                    // Allowed and common: edges reference gate answers by name. Nothing to check, recorded for UI.
                    _ = g;
                }
            }
        }

        // Reachability: end must be reachable from start; disconnected stages are allowed (entered directly).
        var reachable = Reach(scope);
        if (scope.Stages.Count > 0 && !reachable.Contains("end"))
            d.Add(new(Severity.Error, "end-unreachable", $"'end' is not reachable from start in {where} (SPEC §5.3).", file, startLine));

        foreach (var st in scope.Stages.Where(s => !reachable.Contains(s.Name)))
        {
            var entered = m.Automations.Any(a => a.Stage == st.Name) || m.Benchmarks.Any(b => b.Root.Str("stage") == st.Name);
            d.Add(new(Severity.Info, "stage-disconnected",
                entered
                    ? $"Stage '{st.Name}' is not reachable from start; it is entered directly by an automation or benchmark."
                    : $"Stage '{st.Name}' is not reachable from start. Disconnected stages can only be entered by stage-targeted automations or benchmarks.",
                file, st.Line));
        }
    }

    public static HashSet<string> Reach(BlueprintScope scope)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>(scope.StartEdges.Select(e => e.Target));
        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            if (!seen.Add(n)) continue;
            if (scope.Find(n) is { } st)
            {
                foreach (var e in st.Edges) queue.Enqueue(e.Target);
            }
        }

        return seen;
    }

    private static readonly string[] s_perRunOverrides = ["model", "harness", "runner", "secrets", "mcpServers", "requiredRepos"];

    private static void CheckAutomations(FactoryModel m, List<Diagnostic> d)
    {
        foreach (var a in m.Automations)
        {
            if (a.Root is null || a.IsBorrowed) continue;
            if (a.Stage is { } stage)
            {
                if (m.Blueprint is null)
                    d.Add(new(Severity.Error, "automation-stage", $"Automation targets stage '{stage}', but factory.yaml has no blueprint (SPEC §5.4).", a.Path, a.LineOfKey("stage")));
                else if (!m.Blueprint.IsOpaque && m.Blueprint.FindStage(stage) is null)
                    d.Add(new(Severity.Error, "automation-stage", $"Automation targets stage '{stage}', which is not a stage of the blueprint.", a.Path, a.LineOfKey("stage")));

                foreach (var k in s_perRunOverrides.Where(k => a.Root.Has(k)))
                    d.Add(new(Severity.Error, "automation-override", $"A stage-targeted automation must not declare '{k}' (SPEC §5.4).", a.Path, a.LineOfKey(k)));
            }

            if (a.Worker is { } w && !m.WorkerExists(w))
                d.Add(new(Severity.Error, "worker-missing", $"Automation targets worker '{w}', which is not a worker in workers/ or an imported worker.", a.Path, a.LineOfKey("worker")));

            if (a.Root.Str("runner") is { } r && !m.RunnerExists(r))
                d.Add(new(Severity.Error, "runner-missing", $"runner '{r}' does not match runners/{r}.yaml or an imported runner.", a.Path, a.LineOfKey("runner")));

            var unnamed = 0;
            foreach (var t in a.Triggers)
            {
                if (t.IsSchedule && t.Event == "cron_fired" && t.Cron is null)
                    d.Add(new(Severity.Error, "schedule-cron", "Scheduled triggers must declare schedule.cron (UTC) (SPEC §5.4).", a.Path, t.Line));
                if (!t.IsSchedule && t.Cron is not null)
                    d.Add(new(Severity.Error, "schedule-non-schedule", "Only provider: schedule triggers may declare schedule.", a.Path, t.Line));
                if (t.IsSchedule && t.Cron is not null && t.ScheduleName is null && ++unnamed > 1)
                    d.Add(new(Severity.Error, "schedule-unnamed", "At most one inline schedule per automation may omit schedule.name (SPEC §5.4).", a.Path, t.Line));
                if (t.Cron is { } cron && cron.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length is not (5 or 6))
                    d.Add(new(Severity.Warning, "schedule-cron-format", $"'{cron}' does not look like a 5-field cron expression.", a.Path, t.Line));
            }

            CheckRequiredRepos(m, a.Root, a, d);
        }
    }

    private static void CheckScorers(FactoryModel m, List<Diagnostic> d)
    {
        foreach (var group in m.Scorers.GroupBy(s => s.Name).Where(g => g.Count() > 1))
        {
            foreach (var s in group)
                d.Add(new(Severity.Error, "scorer-name", $"Scorer name '{s.Name}' is used by {group.Count()} scorers; names must be unique (SPEC §5.7).", s.Path, s.LineOfKey("name")));
        }

        foreach (var s in m.Scorers)
        {
            if (s.Root is null || s.IsBorrowed) continue;
            foreach (var w in s.Workers.Where(w => !m.WorkerExists(w)))
                d.Add(new(Severity.Error, "worker-missing", $"Scorer targets worker '{w}', which is not a worker in workers/.", s.Path, s.LineOfKey("workers")));

            if (s.Stages.Count > 0 && m.Blueprint is null)
                d.Add(new(Severity.Error, "scorer-stage", "Scorer targets stages, but factory.yaml has no blueprint (SPEC §5.7).", s.Path, s.LineOfKey("stages")));
            else if (m.Blueprint is { IsOpaque: false })
            {
                foreach (var st in s.Stages.Where(st => m.Blueprint.FindStage(st) is null))
                    d.Add(new(Severity.Error, "scorer-stage", $"Scorer targets stage '{st}', which is not a stage of the blueprint.", s.Path, s.LineOfKey("stages")));
            }

            if (s.Root.Has("labels") && s.PassingScore is { } pass)
            {
                var labels = s.Labels;
                if (labels.Count < 2)
                    d.Add(new(Severity.Error, "scorer-labels", "A scorer needs at least 2 labels.", s.Path, s.LineOfKey("labels")));
                if (labels.GroupBy(l => l.Value).Any(g => g.Count() > 1))
                    d.Add(new(Severity.Error, "scorer-labels", "Label values must be unique.", s.Path, s.LineOfKey("labels")));
                if (!labels.Any(l => l.Score >= pass) || !labels.Any(l => l.Score < pass))
                    d.Add(new(Severity.Error, "scorer-labels", $"Labels must include at least one passing (score ≥ {pass}) and one failing (score < {pass}) label (SPEC §5.7).", s.Path, s.LineOfKey("labels")));
            }

            if (s.Root.Get("extends") is null && string.IsNullOrWhiteSpace(s.Body))
                d.Add(new(Severity.Error, "scorer-rubric", "The Markdown body (rubric) of a scorer must not be empty (SPEC §5.7).", s.Path, 1));
        }
    }

    private static void CheckBenchmarks(FactoryModel m, List<Diagnostic> d)
    {
        foreach (var group in m.Benchmarks.GroupBy(b => b.Name).Where(g => g.Count() > 1))
        {
            foreach (var b in group)
                d.Add(new(Severity.Error, "benchmark-name", $"Benchmark suite name '{b.Name}' must be unique.", b.Path, b.LineOfKey("name")));
        }

        foreach (var b in m.Benchmarks)
        {
            if (b.Root is null) continue;
            if (b.Root.Str("worker") is { } w && !m.WorkerExists(w))
                d.Add(new(Severity.Error, "worker-missing", $"Suite targets worker '{w}', which is not a worker in workers/.", b.Path, b.LineOfKey("worker")));
            if (b.Root.Str("stage") is { } st)
            {
                if (m.Blueprint is null)
                    d.Add(new(Severity.Error, "benchmark-stage", "Suite targets a stage, but factory.yaml has no blueprint (SPEC §5.8).", b.Path, b.LineOfKey("stage")));
                else if (!m.Blueprint.IsOpaque && m.Blueprint.FindStage(st) is null)
                    d.Add(new(Severity.Error, "benchmark-stage", $"Suite targets stage '{st}', which is not a stage of the blueprint.", b.Path, b.LineOfKey("stage")));
            }

            var taskFiles = b.Tasks.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
            foreach (var slug in b.TaskSlugs)
            {
                if (!taskFiles.Contains(slug))
                    d.Add(new(Severity.Error, "benchmark-task", $"Task '{slug}' has no benchmarks/{b.Slug}/tasks/{slug}.yaml file (SPEC §5.8).", b.Path, b.LineOfKey("tasks")));
            }

            foreach (var dup in b.TaskSlugs.GroupBy(s => s).Where(g => g.Count() > 1))
                d.Add(new(Severity.Error, "benchmark-task", $"Task '{dup.Key}' is listed more than once.", b.Path, b.LineOfKey("tasks")));

            foreach (var t in b.Tasks.Where(t => !b.TaskSlugs.Contains(t.Name)))
                d.Add(new(Severity.Error, "benchmark-task", $"Task file '{t.Name}.yaml' is not listed in suite.yaml tasks (SPEC §5.8).", t.Path, 1));

            foreach (var dup in b.ConfigurationNames.GroupBy(s => s).Where(g => g.Count() > 1))
                d.Add(new(Severity.Error, "benchmark-config", $"Configuration name '{dup.Key}' must be unique within the suite.", b.Path, b.LineOfKey("configurations")));

            foreach (var cfg in b.Root.Items("configurations"))
            {
                foreach (var wo in cfg.Items("workers"))
                {
                    if (wo.Str("worker") is { } name && !m.Workers.ContainsKey(name))
                        d.Add(new(Severity.Error, "worker-missing", $"Configuration '{cfg.Str("name")}' overrides worker '{name}', which is not in workers/.", b.Path, b.LineOf(wo)));
                }
            }
        }
    }

    private static void CheckImports(FactoryModel m, List<Diagnostic> d)
    {
        foreach (var i in m.Imports.Values)
        {
            if (i.Name is "warp" or "team")
                d.Add(new(Severity.Error, "import-alias", $"'{i.Name}' is reserved and cannot be used as an import alias.", i.Path, 1));
            if (i.Name.Any(char.IsWhiteSpace))
                d.Add(new(Severity.Error, "import-alias", "Import aliases must be space-free.", i.Path, 1));
        }

        var yml = m.Workspace.OfKind(FileKind.Import).GroupBy(f => f.Name).Where(g => g.Count() > 1);
        foreach (var g in yml)
            d.Add(new(Severity.Error, "import-alias", $"Import alias '{g.Key}' is declared by both .yaml and .yml files.", g.First().Path, 1));
    }

    private static void CheckSkills(FactoryModel m, List<Diagnostic> d)
    {
        foreach (var s in m.Skills.Concat(m.Workers.Values.SelectMany(w => w.Skills)))
        {
            if (s.Root is null || s.IsBorrowed) continue;
            if (s.Root.Str("name") is null || s.Root.Str("description") is null)
                d.Add(new(Severity.Warning, "skill-frontmatter", "SKILL.md frontmatter should declare 'name' and 'description' (Agent Skills convention).", s.Path, 1));
            else if (s.Root.Str("name") != s.Folder)
                d.Add(new(Severity.Info, "skill-name", $"Skill name '{s.Root.Str("name")}' differs from its folder name '{s.Folder}'.", s.Path, s.LineOfKey("name")));
        }

        foreach (var w in m.Workers.Values)
        {
            foreach (var local in w.Skills.Where(ls => m.Skills.Any(fs => fs.Name == ls.Name)))
                d.Add(new(Severity.Info, "skill-shadow", $"Worker skill '{local.Name}' takes precedence over the Factory-wide skill with the same name.", local.Path, 1));
        }
    }
}
