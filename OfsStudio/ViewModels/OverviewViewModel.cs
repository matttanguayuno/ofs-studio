using Ofs.Core.Graph;
using Ofs.Core.Model;
using Ofs.Core.Workspace;
using OfsStudio.Services;

namespace OfsStudio.ViewModels;

/// <summary>One file listed under a pill of the Overview's "Also in this factory" row.</summary>
public sealed record AlsoEntry(string Title, string? Detail, string Path);

/// <summary>A repository the factory works on, with its web page when the code forge is known.</summary>
public sealed record RepoLink(string Slug, string? Url, bool Deferred);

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
    }

    private static List<AlsoItem> BuildAlso(FactoryModel model)
    {
        var items = new List<AlsoItem>();
        var bp = model.Blueprint;
        var stageCount = bp?.AllStages().Count() ?? 0;
        var blueprint = bp is null ? "No blueprint: the foreman routes the work"
            : bp.Root.Extends is { } ext ? $"Blueprint from {ext}"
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
