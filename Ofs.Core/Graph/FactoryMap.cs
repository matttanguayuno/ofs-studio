using Ofs.Core.Model;
using Ofs.Core.Yaml;

namespace Ofs.Core.Graph;

/// <summary>Where a worker or runner named in the factory is defined.</summary>
public enum MapPartKind
{
    /// <summary>Defined in this factory.</summary>
    Local,

    /// <summary>Taken from a shared component (<c>alias/name</c>) OFS Studio could not read; its file is in another repository.</summary>
    Shared,

    /// <summary>Borrowed from a shared source OFS Studio read: its file is shown, read-only.</summary>
    Borrowed,

    /// <summary>Named somewhere but defined nowhere: an error the map shows as such.</summary>
    Missing,

    /// <summary>No runner is named, so the runtime picks one.</summary>
    RuntimeDefault,
}

/// <summary>Something that starts work, and the worker it hands the work to.</summary>
/// <param name="Model">The automation file.</param>
/// <param name="Worker">The worker that gets the work, or null when the target cannot be found.</param>
/// <param name="Stage">The blueprint stage it starts at, if it names one.</param>
/// <param name="IsStageMissing">It names a stage the blueprint does not have.</param>
public sealed record MapAutomation(AutomationModel Model, string? Worker, string? Stage, bool IsStageMissing);

/// <summary>A worker, where it runs, and how much of the blueprint it does.</summary>
/// <param name="Name">The name other files use for it.</param>
/// <param name="Model">The worker file, when it is in this factory.</param>
/// <param name="Kind">Local, shared or missing.</param>
/// <param name="Runner">The runner it runs on; null for the runtime's default.</param>
/// <param name="RunnerFromDefaults">The runner comes from <c>workerDefaults</c>, not the worker itself.</param>
/// <param name="Stages">The blueprint stages it does.</param>
public sealed record MapWorker(string Name, WorkerModel? Model, MapPartKind Kind, string? Runner, bool RunnerFromDefaults, IReadOnlyList<BlueprintStage> Stages);

/// <summary>A runner and the workers that run on it.</summary>
/// <param name="Name">Its name; for <see cref="MapPartKind.RuntimeDefault"/>, a placeholder.</param>
/// <param name="Model">The runner file, when it is in this factory.</param>
/// <param name="Kind">Local, shared, missing or the runtime's default.</param>
/// <param name="Workers">The workers on it, in map order. Empty for a runner nothing uses.</param>
/// <param name="IsDefault">It is the runner <c>workerDefaults</c> names.</param>
public sealed record MapRunner(string Name, RunnerModel? Model, MapPartKind Kind, IReadOnlyList<string> Workers, bool IsDefault);

/// <summary>A scorer or benchmark and the workers whose work it checks.</summary>
/// <param name="Model">The scorer or benchmark suite file.</param>
/// <param name="Workers">The workers it checks, through the workers or stages it names.</param>
/// <param name="Stages">The stages it names, if any.</param>
/// <param name="IsWholeTask">It checks every task as a whole rather than one worker's part.</param>
public sealed record MapCheck(Resource Model, IReadOnlyList<string> Workers, IReadOnlyList<string> Stages, bool IsWholeTask)
{
    public bool IsBenchmark => Model is BenchmarkSuiteModel;
}

/// <summary>
/// How the parts of a factory connect: what starts the work, which worker does it, where each worker runs and what
/// checks the result. The Overview draws this as a map.
/// </summary>
public sealed class FactoryMap
{
    /// <summary>Placeholder name of the runner the runtime picks when none is named.</summary>
    public const string RuntimeDefaultRunner = "(runtime default)";

    private FactoryMap(List<MapAutomation> automations, List<MapWorker> workers, List<MapRunner> runners, List<MapCheck> checks, string? entryWorker)
    {
        Automations = automations;
        Workers = workers;
        Runners = runners;
        Checks = checks;
        EntryWorker = entryWorker;
    }

    /// <summary>Every automation, in file order.</summary>
    public IReadOnlyList<MapAutomation> Automations { get; }

    /// <summary>The foreman first, then the workers in the order the blueprint uses them, then the rest by name.</summary>
    public IReadOnlyList<MapWorker> Workers { get; }

    /// <summary>The runners in use, in the order of their first worker, then the runners nothing uses.</summary>
    public IReadOnlyList<MapRunner> Runners { get; }

    /// <summary>Scorers, then benchmark suites.</summary>
    public IReadOnlyList<MapCheck> Checks { get; }

    /// <summary>The worker that gets work nobody routed elsewhere: the foreman, else the blueprint's lead worker.</summary>
    public string? EntryWorker { get; }

    public MapWorker? FindWorker(string? name) => name is null ? null : Workers.FirstOrDefault(w => w.Name == name);

    public MapRunner? FindRunner(string? name) => Runners.FirstOrDefault(r => r.Name == (name ?? RuntimeDefaultRunner));

    /// <summary>The automations that hand work to this worker.</summary>
    public IEnumerable<MapAutomation> AutomationsFor(string worker) => Automations.Where(a => a.Worker == worker);

    /// <summary>The checks that grade or test this worker's work.</summary>
    public IEnumerable<MapCheck> ChecksFor(string worker) => Checks.Where(c => c.Workers.Contains(worker));

    public static FactoryMap Build(FactoryModel model)
    {
        var bp = model.Blueprint;
        var stages = bp?.AllStages().ToList() ?? [];
        var defaultRunner = model.WorkerDefaults.Str("runner");

        // The worker named for each reference: a local file wins, then a local override of a shared one or the borrowed
        // one itself (@alias/name).
        string Resolve(string reference) =>
            model.Workers.ContainsKey(reference) ? reference
            : model.Workers.TryGetValue("@" + reference, out var over) ? over.Name
            : reference;

        string? WorkerOfStage(BlueprintStage s) => (s.Worker ?? s.Nested?.Worker ?? s.Scope.Worker) is { } w ? Resolve(w) : null;

        var entry = model.Foreman?.Name ?? (bp?.Root.Worker is { } lead ? Resolve(lead) : null);

        // Order: foreman, blueprint order, then the rest of the local workers by name.
        var order = new List<string>();
        void Add(string? name)
        {
            if (name is not null && !order.Contains(name)) order.Add(name);
        }

        foreach (var f in model.Foremen) Add(f.Name);
        Add(entry);
        foreach (var s in stages) Add(WorkerOfStage(s));
        foreach (var w in model.Workers.Keys) Add(w);

        var automations = new List<MapAutomation>();
        foreach (var a in model.Automations)
        {
            if (a.Root is null) continue;
            if (a.Stage is { } stageName)
            {
                var st = bp?.FindStage(stageName);
                var w = st is null ? null : WorkerOfStage(st);
                automations.Add(new MapAutomation(a, w, stageName, st is null));
                Add(w);
            }
            else
            {
                var w = a.Worker is { } named ? Resolve(named) : entry;
                automations.Add(new MapAutomation(a, w, null, false));
                Add(w);
            }
        }

        var checks = new List<MapCheck>();
        foreach (var s in model.Scorers)
        {
            if (s.Root is null) continue;
            checks.Add(Check(s, s.Workers, s.Stages, s.ScopeMode is not null));
        }

        foreach (var b in model.Benchmarks)
        {
            if (b.Root is null) continue;
            var worker = b.Root.Str("worker");
            var stage = b.Root.Str("stage");
            checks.Add(Check(b, worker is null ? [] : [worker], stage is null ? [] : [stage], b.Root.Str("scopeMode") is not null));
        }

        MapCheck Check(Resource r, IReadOnlyList<string> workerNames, IReadOnlyList<string> stageNames, bool wholeTask)
        {
            var targets = workerNames.Select(Resolve).ToList();
            foreach (var sn in stageNames)
            {
                if (bp?.FindStage(sn) is { } st && WorkerOfStage(st) is { } w && !targets.Contains(w)) targets.Add(w);
            }

            foreach (var t in targets) Add(t);
            return new MapCheck(r, targets, stageNames, wholeTask);
        }

        var workers = new List<MapWorker>();
        foreach (var name in order)
        {
            model.Workers.TryGetValue(name, out var wm);
            var kind = wm is not null ? (wm.IsBorrowed ? MapPartKind.Borrowed : MapPartKind.Local) : model.IsSharedReference(name) ? MapPartKind.Shared : MapPartKind.Missing;

            // A shared worker brings its own runner; a local one names its own or takes workerDefaults.
            string? runner = null;
            var fromDefaults = false;
            if (wm is not null)
            {
                runner = wm.Runner;
                if (runner is null && defaultRunner is not null && !wm.Root.Has("runner"))
                {
                    runner = defaultRunner;
                    fromDefaults = true;
                }
            }

            var own = stages.Where(s => s.Worker is { } sw && Resolve(sw) == name).ToList();
            workers.Add(new MapWorker(name, wm, kind, runner, fromDefaults, own));
        }

        var runners = new List<MapRunner>();
        var usedBy = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var w in workers.Where(w => w.Model is not null))
        {
            var key = w.Runner ?? RuntimeDefaultRunner;
            if (!usedBy.TryGetValue(key, out var list)) usedBy[key] = list = [];
            list.Add(w.Name);
        }

        foreach (var (name, users) in usedBy)
        {
            if (name == RuntimeDefaultRunner)
            {
                runners.Add(new MapRunner(name, null, MapPartKind.RuntimeDefault, users, false));
                continue;
            }

            var rm = model.FindRunner(name);
            var kind = rm is not null ? (rm.IsBorrowed ? MapPartKind.Borrowed : MapPartKind.Local) : model.IsSharedReference(name) ? MapPartKind.Shared : MapPartKind.Missing;
            runners.Add(new MapRunner(name, rm, kind, users, name == defaultRunner));
        }

        foreach (var (name, rm) in model.Runners)
        {
            if (usedBy.ContainsKey(name) || (name.StartsWith('@') && usedBy.ContainsKey(name[1..]))) continue;
            runners.Add(new MapRunner(name, rm, rm.IsBorrowed ? MapPartKind.Borrowed : MapPartKind.Local, [], name == defaultRunner));
        }

        return new FactoryMap(automations, workers, runners, checks, entry);
    }
}
