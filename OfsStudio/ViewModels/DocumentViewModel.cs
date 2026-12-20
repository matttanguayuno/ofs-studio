using System.Collections.ObjectModel;
using Ofs.Core;
using Ofs.Core.Model;
using Ofs.Core.Workspace;

namespace OfsStudio.ViewModels;

/// <summary>Text editor for one file of the tree plus a details panel.</summary>
[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class DocumentViewModel : ObservableObject
{
    private readonly Action<FactoryFile> _changed;
    private bool _loading;

    public DocumentViewModel(Action<FactoryFile> changed) => _changed = changed;

    /// <summary>Raised to move the caret to a 1-based line.</summary>
    public event Action<int>? RevealLineRequested;

    public FactoryFile? File { get; private set; }

    [ObservableProperty]
    private string _text = "";

    [ObservableProperty]
    private string _path = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(KindTitle))]
    private string _kindText = "";

    public string KindTitle => KindText.ToUpperInvariant();

    [ObservableProperty]
    private string _glyph = Glyphs.Document;

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string? _subtitle;

    [ObservableProperty]
    private string _schemaText = "";

    [ObservableProperty]
    private bool _isDirty;

    /// <summary>A borrowed file: it belongs to a shared source, so it cannot be changed here.</summary>
    [ObservableProperty]
    private bool _isReadOnly;

    /// <summary>"Borrowed from … Change it there, or extend it in this factory."</summary>
    [ObservableProperty]
    private string _borrowedText = "";

    /// <summary>The borrowed file on github.com.</summary>
    [ObservableProperty]
    private string? _borrowedUrl;

    public ObservableCollection<ProblemItem> Problems { get; } = [];

    public ObservableCollection<SettingRow> Details { get; } = [];

    public ObservableCollection<SettingRow> Effective { get; } = [];

    public bool HasProblems => Problems.Count > 0;

    public bool HasNoProblems => Problems.Count == 0;

    public string ProblemsHeading => ProblemHeading.ForCount(Problems.Count);

    public bool HasEffective => Effective.Count > 0;

    public bool HasDetails => Details.Count > 0;

    [ObservableProperty]
    private string _effectiveTitle = "";

    public void Open(FactoryFile file, AnalysisResult? analysis)
    {
        _loading = true;
        File = file;
        Path = file.Path;
        Text = file.Text;
        IsDirty = file.IsDirty;
        IsReadOnly = file.IsBorrowed;
        KindText = KindLabel(file.Kind);
        Glyph = GlyphFor(file.Kind);
        SchemaText = file.Kind.SchemaFile() is { } s ? $"Validated against {s}" : file.Kind == FileKind.StagePrompt ? "Stage prompt (Markdown)" : "Not schema-validated";
        _loading = false;
        Refresh(analysis);
    }

    /// <summary>Picks up text changed elsewhere (for example a blueprint edit of factory.yaml).</summary>
    public void Reload(AnalysisResult? analysis)
    {
        if (File is null) return;
        if (Text.Replace("\r\n", "\n").Replace('\r', '\n') != File.Text)
        {
            _loading = true;
            Text = File.Text;
            _loading = false;
        }

        IsDirty = File.IsDirty;
        Refresh(analysis);
    }

    public void RevealLine(int line)
    {
        if (line > 0) RevealLineRequested?.Invoke(line);
    }

    [RelayCommand]
    private void RevealProblem(ProblemItem? problem)
    {
        if (problem is not null) RevealLine(problem.Diagnostic.Line);
    }

    partial void OnTextChanged(string value)
    {
        if (_loading || File is null || File.IsBorrowed) return;
        var normalized = FactoryFile.Normalize(value);
        if (normalized == File.Text) return;
        File.Text = normalized;
        IsDirty = File.IsDirty;
        _changed(File);
    }

    public void Refresh(AnalysisResult? analysis)
    {
        Problems.Clear();
        Details.Clear();
        Effective.Clear();
        if (File is null) return;
        if (analysis is not null)
        {
            foreach (var d in analysis.For(File.Path)) Problems.Add(new ProblemItem(d));
        }

        var model = analysis?.Model;
        var resource = model?.ResourceFor(File.Path);
        if (File.BorrowedFrom is { } alias && model?.Shared.GetValueOrDefault(alias) is { } shared)
        {
            var folder = File.SourcePath.Split('/')[0];
            var own = folder switch
            {
                "workers" => "or make a worker of your own that extends it",
                "runners" => "or make a runner of your own that extends it",
                "scorers" => "or make a scorer of your own that extends it",
                "automations" => "or make an automation of your own that extends it",
                "blueprints" => "or change who does each stage and its gates in factory.yaml",
                _ => null,
            };
            BorrowedText = $"Borrowed from {shared.Title} ({shared.Source.Slug}), so it is read-only here. "
                + (own is null ? "Change it in that repository." : $"Change it in that repository, {own}.");
            BorrowedUrl = shared.Source.WebUrl(File.SourcePath);
        }
        else
        {
            BorrowedText = File.IsBorrowed ? "Borrowed from a shared source, so it is read-only here." : "";
            BorrowedUrl = null;
        }

        Title = resource switch
        {
            AutomationModel a => a.Title,
            BenchmarkTaskModel t => t.Title,
            null when File.Kind == FileKind.Factory => model?.Name ?? "factory.yaml",
            null => File.FileName,
            _ => resource.ShortName,
        };
        Subtitle = resource?.Description ?? (File.Kind == FileKind.Factory ? model?.Description : null);

        Details.Add(new SettingRow("kind", KindText, "", false));
        switch (resource)
        {
            case WorkerModel w:
                Details.Add(new SettingRow("role", w.EffectiveRole, w.DeclaredRole is null && w.BaseWorker is not null ? "from the worker it extends" : "", w.IsForeman));
                if (w.Extends is { } ext) Details.Add(new SettingRow("extends", ext, w.BaseWorker is { } bw ? bw.Path : "", false));
                if (w.IsBorrowed) Details.Add(new SettingRow("used", model?.Workers.ContainsValue(w) == true ? $"as {w.Name}" : "through the workers that extend it", "", false));
                if (w.SpawnableBy is { } sb) Details.Add(new SettingRow("spawnableBy", sb.Count == 0 ? "nobody" : string.Join(", ", sb), "", false));
                if (w.Skills.Count > 0) Details.Add(new SettingRow("skills", string.Join(", ", w.Skills.Select(s => s.Name)), "", false));
                var stages = model?.Blueprint?.AllStages().Where(s => model.FindWorker(s.Worker) == w).Select(s => s.Name).ToList() ?? [];
                if (stages.Count > 0) Details.Add(new SettingRow("stages", string.Join(", ", stages), "", false));
                EffectiveTitle = "Effective settings";
                foreach (var s in EffectiveSettings.ForWorker(model!, w)) Effective.Add(new SettingRow(s.Setting, s.Value, s.Source, s.IsOverride));
                break;
            case AutomationModel a:
                Details.Add(new SettingRow("enabled", a.Enabled ? "yes" : "no", "", false));
                Details.Add(new SettingRow("target", a.Stage is { } st ? $"stage {st}" : $"worker {a.Worker ?? model?.Foreman?.Name ?? "foreman"}", "", false));
                foreach (var t in a.Triggers) Details.Add(new SettingRow("trigger", t.Summary, "", false));
                EffectiveTitle = "Effective settings";
                foreach (var s in EffectiveSettings.ForAutomation(model!, a)) Effective.Add(new SettingRow(s.Setting, s.Value, s.Source, s.IsOverride));
                break;
            case RunnerModel r:
                Details.Add(new SettingRow("os", r.Os, "", false));
                if (r.Arch is { } arch) Details.Add(new SettingRow("arch", arch, "", false));
                if (r.Image is { } img) Details.Add(new SettingRow("image", img, "", false));
                if (r.Shape is { Length: > 0 } shape) Details.Add(new SettingRow("shape", shape, "", false));
                var users = model?.Workers.Values.Where(x => model.FindRunner(x.Runner) == r).Select(x => x.Name).ToList() ?? [];
                Details.Add(new SettingRow("used by", users.Count == 0 ? "—" : string.Join(", ", users), "", false));
                break;
            case ScorerModel sc:
                Details.Add(new SettingRow("name", sc.Name, "", false));
                Details.Add(new SettingRow("scores", sc.TargetSummary, "", false));
                if (sc.PassingScore is { } ps) Details.Add(new SettingRow("passing", ps.ToString("0.##"), "", false));
                foreach (var l in sc.Labels) Details.Add(new SettingRow($"label {l.Value}", $"{l.Score:0.##} — {l.Description}", "", false));
                break;
            case BenchmarkSuiteModel b:
                Details.Add(new SettingRow("target", b.TargetSummary, "", false));
                Details.Add(new SettingRow("tasks", $"{b.Tasks.Count} of {b.TaskSlugs.Count} found", "", false));
                if (b.ConfigurationNames.Count > 0) Details.Add(new SettingRow("configurations", string.Join(", ", b.ConfigurationNames), "", false));
                break;
            case WebhookModel wh:
                Details.Add(new SettingRow("authMode", wh.AuthMode, "", false));
                if (wh.SecretName is { } sn) Details.Add(new SettingRow("secret", sn, "", false));
                break;
            case SkillModel sk:
                if (sk.Worker is { } owner) Details.Add(new SettingRow("worker", owner, "", false));
                break;
            case null when File.Kind == FileKind.Factory && model is not null:
                Details.Add(new SettingRow("schemaVersion", model.SchemaVersion ?? "—", "", false));
                Details.Add(new SettingRow("repositories", model.Repositories.Count.ToString(), "", false));
                Details.Add(new SettingRow("workers", model.Workers.Count.ToString(), "", false));
                Details.Add(new SettingRow("stages", (model.Blueprint?.AllStages().Count() ?? 0).ToString(), "", false));
                break;
            case null when File.Kind == FileKind.StagePrompt && model?.Blueprint is { } bp:
                var users2 = bp.AllStages().Where(s => s.PromptFile == File.Path).Select(s => s.Name).ToList();
                Details.Add(new SettingRow("used by", users2.Count == 0 ? "no stage" : string.Join(", ", users2), "", false));
                break;
        }

        OnPropertyChanged(nameof(HasProblems));
        OnPropertyChanged(nameof(HasNoProblems));
        OnPropertyChanged(nameof(ProblemsHeading));
        OnPropertyChanged(nameof(HasEffective));
        OnPropertyChanged(nameof(HasDetails));
    }

    public static string KindLabel(FileKind kind) => kind switch
    {
        FileKind.Factory => "Factory",
        FileKind.Import => "Import",
        FileKind.StagePrompt => "Stage prompt",
        FileKind.Worker => "Worker",
        FileKind.WorkerSkill => "Worker skill",
        FileKind.Skill => "Skill",
        FileKind.SkillAsset => "Skill asset",
        FileKind.Automation => "Automation",
        FileKind.Runner => "Runner",
        FileKind.Router => "Router",
        FileKind.Webhook => "Webhook",
        FileKind.Scorer => "Scorer",
        FileKind.BenchmarkSuite => "Benchmark suite",
        FileKind.BenchmarkTask => "Benchmark task",
        FileKind.Readme => "Readme",
        _ => "File",
    };

    public static string GlyphFor(FileKind kind) => kind switch
    {
        FileKind.Factory => Glyphs.Factory,
        FileKind.Import => Glyphs.Import,
        FileKind.StagePrompt => Glyphs.Page,
        FileKind.Worker => Glyphs.Worker,
        FileKind.WorkerSkill or FileKind.Skill or FileKind.SkillAsset => Glyphs.Skill,
        FileKind.Automation => Glyphs.Automation,
        FileKind.Runner => Glyphs.Runner,
        FileKind.Webhook => Glyphs.Webhook,
        FileKind.Scorer => Glyphs.Scorer,
        FileKind.BenchmarkSuite or FileKind.BenchmarkTask => Glyphs.Benchmark,
        _ => Glyphs.Document,
    };
}
