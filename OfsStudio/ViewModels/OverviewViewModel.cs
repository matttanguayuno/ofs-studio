using Ofs.Core.Graph;
using Ofs.Core.Model;
using Ofs.Core.Sharing;
using Ofs.Core.Workspace;
using OfsStudio.Services;

namespace OfsStudio.ViewModels;

/// <summary>One file listed under a pill of the Overview's "Also in this factory" row.</summary>
public sealed record AlsoEntry(string Title, string? Detail, string Path);

/// <summary>A repository the factory works on, with its web page when the code forge is known.</summary>
public sealed record RepoLink(string Slug, string? Url, bool Deferred);

/// <summary>Where a source of borrowed parts stands: read, being read, or not readable.</summary>
public enum BorrowState
{
    Loaded,
    Loading,
    Failed,
}

/// <summary>A source the factory borrows parts from, for the Overview's "Borrows from" row.</summary>
/// <param name="Alias">The import's name (imports/alias.yaml).</param>
/// <param name="Title">The source's display name, or where it is when it could not be read.</param>
/// <param name="Detail">What is borrowed ("7 parts"), or why it could not be read.</param>
/// <param name="Tooltip">The parts by kind, or the full problem.</param>
/// <param name="Url">The source on GitHub.</param>
/// <param name="ImportPath">The import file.</param>
public sealed record BorrowLink(string Alias, string Title, string Detail, string Tooltip, string? Url, string ImportPath, BorrowState State);

/// <summary>
/// A pill in the Overview's "Also in this factory" row: the blueprint, or a kind of part the map does not draw, with
/// the files to open.
/// </summary>
public sealed record AlsoItem(string Label, string Glyph, IReadOnlyList<AlsoEntry> Entries, bool IsBlueprint = false);

[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class OverviewViewModel(IStudioHost host) : ObservableObject
{
    [ObservableProperty]
    private string _name = "";

    [ObservableProperty]
    private string? _description;

    [ObservableProperty]
    private string _healthTitle = "";

    [ObservableProperty]
    private string _healthText = "";

    [ObservableProperty]
    private bool _isHealthy;

    public bool IsUnhealthy => !IsHealthy;

    partial void OnIsHealthyChanged(bool value) => OnPropertyChanged(nameof(IsUnhealthy));

    /// <summary>The factory the map is drawn from.</summary>
    public FactoryModel? Model { get; private set; }

    /// <summary>What starts the work, who does it, where it runs and what checks it.</summary>
    public FactoryMap? Map { get; private set; }

    public WorkerPalette Palette => host.Palette;

    /// <summary>The repositories the factory works on, shown under its description.</summary>
    public IReadOnlyList<RepoLink> Repositories { get; private set; } = [];

    /// <summary>The shared sources the factory borrows parts from, shown under the repositories.</summary>
    public IReadOnlyList<BorrowLink> Borrowed { get; private set; } = [];

    /// <summary>Reads the borrowed parts again after a failure.</summary>
    public IRelayCommand ReloadSharedCommand => host.ReloadSharedCommand;

    /// <summary>The blueprint, then skills, webhooks, integrations, imports and source files.</summary>
    public IReadOnlyList<AlsoItem> Also { get; private set; } = [];

    [RelayCommand]
    private void OpenBlueprint() => host.ShowBlueprint();

    [RelayCommand]
    private void Open(string? path)
    {
        if (path is not null) host.OpenFile(path);
    }

    public void Refresh()
    {
        var analysis = host.Analysis;
        var model = analysis?.Model;
        Model = model;
        Map = model is null ? null : FactoryMap.Build(model);
        Also = model is null ? [] : BuildAlso(model);
        Repositories = model is null ? [] : model.Repositories.Select(r => new RepoLink(r.Slug, r.WebUrl(model.CodeForges), r.Deferred)).ToList();
        Borrowed = model is null ? [] : BuildBorrowed(model, host.IsSharedLoading);
        if (model is not null && analysis is not null)
        {
            Name = model.Name;
            Description = model.Description;
            IsHealthy = analysis.ErrorCount == 0;
            HealthTitle = analysis.ErrorCount > 0 ? Plural(analysis.ErrorCount, "error") + (analysis.WarningCount > 0 ? $", {Plural(analysis.WarningCount, "warning")}" : "")
                : analysis.WarningCount > 0 ? Plural(analysis.WarningCount, "warning")
                : "Valid";
            HealthText = analysis.ErrorCount > 0 ? "Fix the problems listed at the bottom of the window before handing this factory to a runtime."
                : model.IsSupportedVersion ? $"Every file matches the Open Factory Spec {FactoryModel.SpecVersion}."
                : "Structural checks pass. Schema validation was skipped for this schemaVersion.";
        }

        OnPropertyChanged(nameof(Model));
        OnPropertyChanged(nameof(Map));
        OnPropertyChanged(nameof(Also));
        OnPropertyChanged(nameof(Repositories));
        OnPropertyChanged(nameof(Borrowed));
    }

    private static List<BorrowLink> BuildBorrowed(FactoryModel model, bool loading)
    {
        var links = new List<BorrowLink>();
        foreach (var spec in SharedParts.ReadImports(model.Workspace))
        {
            var importPath = model.Imports.GetValueOrDefault(spec.Alias)?.Path ?? $"imports/{spec.Alias}.yaml";
            var problem = model.Workspace.Shared?.Problems.GetValueOrDefault(spec.Alias);
            if (model.Shared.TryGetValue(spec.Alias, out var shared))
            {
                var kinds = new List<string>();
                void Count(int n, string word)
                {
                    if (n > 0) kinds.Add(Plural(n, word));
                }

                Count(shared.Blueprints.Count, "blueprint");
                Count(shared.Workers.Count, "worker");
                Count(shared.Runners.Count, "runner");
                Count(shared.Scorers.Count, "scorer");
                Count(shared.Automations.Count, "automation");
                Count(shared.Skills.Count, "skill");
                var total = shared.Blueprints.Count + shared.Workers.Count + shared.Runners.Count + shared.Scorers.Count
                    + shared.Automations.Count + shared.Skills.Count;
                links.Add(new BorrowLink(spec.Alias, shared.Title, Plural(total, "part"),
                    $"{spec.SourceLabel}\n{(kinds.Count == 0 ? "Nothing selected yet" : string.Join(", ", kinds))}",
                    shared.Source.HomeUrl, importPath, BorrowState.Loaded));
            }
            else if (loading && problem is null)
            {
                links.Add(new BorrowLink(spec.Alias, spec.Slug, "reading…", $"Reading the parts from {spec.SourceLabel}", null, importPath, BorrowState.Loading));
            }
            else if (problem is not null)
            {
                links.Add(new BorrowLink(spec.Alias, spec.Slug, "could not be read", problem,
                    spec.IsGitHub ? $"https://github.com/{spec.Slug}" : null, importPath, BorrowState.Failed));
            }
        }

        return links;
    }

    private static List<AlsoItem> BuildAlso(FactoryModel model)
    {
        var items = new List<AlsoItem>();
        var bp = model.Blueprint;
        var stageCount = bp?.AllStages().Count() ?? 0;
        var blueprint = bp is null ? "No blueprint: the foreman routes the work"
            : bp.Root.IsOpaque ? $"Blueprint from {bp.Root.Extends}"
            : bp.Root.IsBorrowed ? $"Blueprint · {Plural(stageCount, "stage")}, from {bp.Root.Extends}"
            : $"Blueprint · {Plural(stageCount, "stage")}";
        items.Add(new AlsoItem(blueprint, Glyphs.Blueprint, [], IsBlueprint: true));

        var skills = model.Skills.OrderBy(s => s.Name, StringComparer.Ordinal)
            .Concat(model.Workers.Values.SelectMany(w => w.Skills).OrderBy(s => s.Worker, StringComparer.Ordinal).ThenBy(s => s.Name, StringComparer.Ordinal))
            .Select(s => new AlsoEntry(s.Name, s.Worker is { } w ? $"{w} only" : "shared", s.Path)).ToList();
        Add(items, skills, "skill", Glyphs.Skill);
        Add(items, model.Webhooks.Select(h => new AlsoEntry(h.Name, $"auth: {h.AuthMode}", h.Path)).ToList(), "webhook", Glyphs.Webhook);
        Add(items, model.Integrations.Select(i => new AlsoEntry(i, null, "factory.yaml")).ToList(), "integration", Glyphs.Cloud);
        Add(items, model.Imports.Values.Select(i => new AlsoEntry(i.Name, string.IsNullOrEmpty(i.Source) ? null : $"from {i.Source}", i.Path)).ToList(), "import", Glyphs.Import);

        var files = model.Workspace.Files
            .Where(f => f.Kind is FileKind.Factory or FileKind.Readme or FileKind.StagePrompt or FileKind.Other)
            .OrderBy(f => f.Kind switch { FileKind.Factory => 0, FileKind.Readme => 1, FileKind.StagePrompt => 2, _ => 3 })
            .ThenBy(f => f.Path, StringComparer.Ordinal)
            .Select(f => new AlsoEntry(f.Path, f.Kind switch
            {
                FileKind.Factory => "settings and blueprint",
                FileKind.Readme => "read me",
                FileKind.StagePrompt => "stage prompt",
                _ => null,
            }, f.Path)).ToList();
        Add(items, files, "source file", Glyphs.Document);
        return items;
    }

    private static void Add(List<AlsoItem> items, List<AlsoEntry> entries, string word, string glyph, string? plural = null)
    {
        if (entries.Count > 0) items.Add(new AlsoItem(Plural(entries.Count, word, plural), glyph, entries));
    }

    private static string Plural(int n, string word, string? plural = null) => $"{n} {(n == 1 ? word : plural ?? word + "s")}";
}
