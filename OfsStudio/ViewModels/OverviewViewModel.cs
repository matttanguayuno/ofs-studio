using System.Collections.ObjectModel;
using System.Windows.Input;
using Microsoft.UI.Xaml.Media;
using Ofs.Core;
using Ofs.Core.Model;
using Ofs.Core.Yaml;
using OfsStudio.Services;

namespace OfsStudio.ViewModels;

[Microsoft.UI.Xaml.Data.Bindable]
public sealed class StatItem(string value, string label, string glyph)
{
    public string Value { get; } = value;

    public string Label { get; } = label;

    public string Glyph { get; } = glyph;
}

[Microsoft.UI.Xaml.Data.Bindable]
public sealed class CardItem
{
    public string Title { get; init; } = "";

    public string? Badge { get; init; }

    public bool HasBadge => !string.IsNullOrEmpty(Badge);

    public string? Subtitle { get; init; }

    public bool HasSubtitle => !string.IsNullOrEmpty(Subtitle);

    public string? Description { get; init; }

    public bool HasDescription => !string.IsNullOrEmpty(Description);

    public string? Meta { get; init; }

    public bool HasMeta => !string.IsNullOrEmpty(Meta);

    private readonly Brush? _accent;
    private readonly Brush? _tint;

    public Brush Accent { get => _accent ?? WorkerPalette.Resource("OnSurfaceVariantBrush"); init => _accent = value; }

    public Brush Tint { get => _tint ?? WorkerPalette.Resource("SurfaceVariantBrush"); init => _tint = value; }

    public bool HasAccentBar => _accent is not null;

    public string Glyph { get; init; } = Glyphs.Document;

    public bool IsMuted { get; init; }

    public double ContentOpacity => IsMuted ? 0.55 : 1;

    public string? Path { get; init; }

    public ICommand? OpenCommand { get; init; }
}

[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class OverviewViewModel(IStudioHost host) : ObservableObject
{
    [ObservableProperty]
    private string _name = "";

    [ObservableProperty]
    private string? _description;

    [ObservableProperty]
    private string _versionText = "";

    [ObservableProperty]
    private bool _isSupportedVersion = true;

    [ObservableProperty]
    private string _healthTitle = "";

    [ObservableProperty]
    private string _healthText = "";

    [ObservableProperty]
    private bool _isHealthy;

    public bool IsUnhealthy => !IsHealthy;

    partial void OnIsHealthyChanged(bool value) => OnPropertyChanged(nameof(IsUnhealthy));

    public ObservableCollection<StatItem> Stats { get; } = [];

    public ObservableCollection<CardItem> Workers { get; } = [];

    public ObservableCollection<CardItem> Automations { get; } = [];

    public ObservableCollection<CardItem> Runners { get; } = [];

    public ObservableCollection<CardItem> Repositories { get; } = [];

    public ObservableCollection<CardItem> Quality { get; } = [];

    public bool HasAutomations => Automations.Count > 0;

    public bool HasRunners => Runners.Count > 0;

    public bool HasRepositories => Repositories.Count > 0;

    public bool HasQuality => Quality.Count > 0;

    [ObservableProperty]
    private string _blueprintSummary = "";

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
        Stats.Clear();
        Workers.Clear();
        Automations.Clear();
        Runners.Clear();
        Repositories.Clear();
        Quality.Clear();
        if (model is null || analysis is null) return;

        Name = model.Name;
        Description = model.Description;
        IsSupportedVersion = model.IsSupportedVersion;
        VersionText = model.SchemaVersion is { } v ? $"schemaVersion {v}" : "no schemaVersion";
        IsHealthy = analysis.ErrorCount == 0;
        HealthTitle = analysis.ErrorCount > 0 ? Plural(analysis.ErrorCount, "error") + (analysis.WarningCount > 0 ? $", {Plural(analysis.WarningCount, "warning")}" : "")
            : analysis.WarningCount > 0 ? Plural(analysis.WarningCount, "warning")
            : "Valid Factory";
        HealthText = analysis.ErrorCount > 0 ? "Fix the problems listed below before handing this tree to a runtime."
            : model.IsSupportedVersion ? $"Every file matches the Open Factory Spec {FactoryModel.SpecVersion} schemas and cross-file rules."
            : "Structural checks pass. Schema validation was skipped for this schemaVersion.";

        var bp = model.Blueprint;
        var stageCount = bp?.AllStages().Count() ?? 0;
        Stats.Add(new StatItem(model.Workers.Count.ToString(), model.Workers.Count == 1 ? "worker" : "workers", Glyphs.Workers));
        Stats.Add(new StatItem(stageCount.ToString(), stageCount == 1 ? "stage" : "stages", Glyphs.Blueprint));
        Stats.Add(new StatItem(model.Automations.Count.ToString(), model.Automations.Count == 1 ? "automation" : "automations", Glyphs.Automation));
        Stats.Add(new StatItem(model.Runners.Count.ToString(), model.Runners.Count == 1 ? "runner" : "runners", Glyphs.Runner));
        Stats.Add(new StatItem(model.Scorers.Count.ToString(), model.Scorers.Count == 1 ? "scorer" : "scorers", Glyphs.Scorer));
        Stats.Add(new StatItem(model.Benchmarks.Count.ToString(), model.Benchmarks.Count == 1 ? "benchmark" : "benchmarks", Glyphs.Benchmark));

        BlueprintSummary = bp is null ? "No blueprint — the foreman routes work itself."
            : bp.Root.Extends is { } ext ? $"Blueprint extends {ext}."
            : $"{Plural(stageCount, "stage")}, {Plural(bp.AllScopes().Count() - 1, "sub-workflow")}, {Plural(bp.AllStages().Sum(s => s.Gates.Count), "human gate")}.";

        foreach (var w in model.Workers.Values.OrderByDescending(w => w.IsForeman).ThenBy(w => w.Name, StringComparer.Ordinal))
        {
            var engine = w.Model is { } m ? m : w.Harness?.Str("type") is { } h ? $"harness: {h}" : "inherits defaults";
            var stages = bp?.AllStages().Count(s => s.Worker == w.Name) ?? 0;
            var meta = new List<string> { engine };
            if (w.Runner is { } r) meta.Add($"runner: {r}");
            if (stages > 0) meta.Add(Plural(stages, "stage"));
            if (w.Skills.Count > 0) meta.Add(Plural(w.Skills.Count, "skill"));
            Workers.Add(new CardItem
            {
                Title = w.Name,
                Badge = w.IsForeman ? "foreman" : w.EffectiveRole == "custom" ? null : w.EffectiveRole,
                Description = FirstSentence(w.Description),
                Meta = string.Join(" · ", meta),
                Accent = host.Palette.BrushFor(w.Name),
                Tint = host.Palette.TintFor(w.Name),
                Glyph = Glyphs.Worker,
                Path = w.Path,
                OpenCommand = OpenCommand,
            });
        }

        foreach (var a in model.Automations)
        {
            Automations.Add(new CardItem
            {
                Title = a.Title,
                Badge = a.Enabled ? null : "disabled",
                Subtitle = string.Join("  ·  ", a.Triggers.Select(t => t.Summary)),
                Meta = a.Stage is { } st ? $"→ stage {st}" : $"→ {a.Worker ?? model.Foreman?.Name ?? "foreman"}",
                Glyph = Glyphs.Automation,
                IsMuted = !a.Enabled,
                Path = a.Path,
                OpenCommand = OpenCommand,
            });
        }

        foreach (var r in model.Runners.Values)
        {
            Runners.Add(new CardItem
            {
                Title = r.Name,
                Subtitle = string.Join(" · ", new[] { r.Os, r.Arch, r.Shape }.Where(x => !string.IsNullOrEmpty(x))),
                Meta = r.Image,
                Glyph = Glyphs.Runner,
                Path = r.Path,
                OpenCommand = OpenCommand,
            });
        }

        foreach (var repo in model.Repositories)
        {
            Repositories.Add(new CardItem
            {
                Title = repo.Slug,
                Subtitle = repo.CodeForge ?? model.CodeForges.FirstOrDefault(),
                Badge = repo.Deferred ? "deferred" : null,
                Glyph = Glyphs.Repo,
                Path = "factory.yaml",
                OpenCommand = OpenCommand,
            });
        }

        foreach (var s in model.Scorers)
        {
            Quality.Add(new CardItem
            {
                Title = s.Name,
                Badge = "scorer",
                Subtitle = s.TargetSummary,
                Meta = s.PassingScore is { } p ? $"passing ≥ {p:0.##}" : Plural(s.Labels.Count, "label"),
                Glyph = Glyphs.Scorer,
                Path = s.Path,
                OpenCommand = OpenCommand,
            });
        }

        foreach (var b in model.Benchmarks)
        {
            Quality.Add(new CardItem
            {
                Title = b.Name,
                Badge = "benchmark",
                Subtitle = b.TargetSummary,
                Meta = Plural(b.Tasks.Count, "task"),
                Glyph = Glyphs.Benchmark,
                Path = b.Path,
                OpenCommand = OpenCommand,
            });
        }

        OnPropertyChanged(nameof(HasAutomations));
        OnPropertyChanged(nameof(HasRunners));
        OnPropertyChanged(nameof(HasRepositories));
        OnPropertyChanged(nameof(HasQuality));
    }

    private static string Plural(int n, string word) => $"{n} {word}{(n == 1 ? "" : "s")}";

    private static string? FirstSentence(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Replace('\n', ' ').Trim();
        return t.Length > 160 ? t[..157].TrimEnd() + "…" : t;
    }
}
