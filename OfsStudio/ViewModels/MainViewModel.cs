using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;
using Ofs.Core;
using Ofs.Core.Editing;
using Ofs.Core.Samples;
using Ofs.Core.Workspace;
using OfsStudio.Services;
using Windows.Storage;

namespace OfsStudio.ViewModels;

public enum StudioView
{
    Welcome,
    Overview,
    Blueprint,
    Document,
    Changes,

    /// <summary>"How AI factories work": a picture-first explainer for newcomers.</summary>
    Learn,
}

[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class MainViewModel : ObservableObject, IStudioHost
{
    private const string OverviewId = "#overview";
    private const string BlueprintId = "#blueprint";
    private const string ChangesId = "#changes";

    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _reanalyzeTimer;
    private readonly DispatcherQueueTimer _statusTimer;
    private bool _reanalyzeQueued;

    public MainViewModel()
    {
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _reanalyzeTimer = _dispatcher.CreateTimer();
        _reanalyzeTimer.Interval = TimeSpan.FromMilliseconds(350);
        _reanalyzeTimer.IsRepeating = false;
        _reanalyzeTimer.Tick += (_, _) => Reanalyze();
        _statusTimer = _dispatcher.CreateTimer();
        _statusTimer.Interval = TimeSpan.FromSeconds(6);
        _statusTimer.IsRepeating = false;
        _statusTimer.Tick += (_, _) => StatusMessage = null;

        Overview = new OverviewViewModel(this);
        Blueprint = new BlueprintViewModel(this);
        Document = new DocumentViewModel(OnDocumentEdited);
        Changes = new ChangesViewModel(this);
        foreach (var s in SampleCatalog.Samples) Samples.Add(s);
        SampleCard Card(string id, string title) => new(id, title, SampleCatalog.Samples.First(s => s.Id == id).Description, OpenSampleCommand);
        SampleCards = [Card("acme-engineering", "Full example"), Card("quickstart", "Smallest factory"), Card("needs-fixes", "See how errors look")];
    }

    /// <summary>Asks the user to confirm discarding unsaved edits. Set by the page.</summary>
    public Func<string, Task<bool>>? ConfirmDiscardAsync { get; set; }

    public OverviewViewModel Overview { get; }

    public BlueprintViewModel Blueprint { get; }

    public DocumentViewModel Document { get; }

    public ChangesViewModel Changes { get; }

    public WorkerPalette Palette { get; } = new();

    public ObservableCollection<SampleInfo> Samples { get; } = [];

    /// <summary>The samples as pictures on the start page.</summary>
    public IReadOnlyList<SampleCard> SampleCards { get; }

    public ObservableCollection<ExplorerItem> Explorer { get; } = [];

    public ObservableCollection<ProblemItem> Problems { get; } = [];

    public FactoryWorkspace? Workspace { get; private set; }

    public AnalysisResult? Analysis { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWelcome), nameof(IsOverview), nameof(IsBlueprint), nameof(IsDocument), nameof(IsChanges), nameof(IsLearn), nameof(HasWorkspace), nameof(IsInspectorVisible))]
    private StudioView _view = StudioView.Welcome;

    public bool IsWelcome => View == StudioView.Welcome;

    public bool IsOverview => View == StudioView.Overview;

    public bool IsBlueprint => View == StudioView.Blueprint;

    public bool IsDocument => View == StudioView.Document;

    public bool IsChanges => View == StudioView.Changes;

    public bool IsLearn => View == StudioView.Learn;

    /// <summary>The factory's own pages (top bar, files, status bar) show; the start page and the explainer stand alone.</summary>
    public bool HasWorkspace => Workspace is not null && View is not (StudioView.Welcome or StudioView.Learn);

    public bool IsInspectorVisible => IsBlueprint && Blueprint.HasBlueprint;

    [ObservableProperty]
    private string _factoryName = "";

    [ObservableProperty]
    private string _sourceText = "";

    [ObservableProperty]
    private string _versionText = "";

    [ObservableProperty]
    private bool _isSupportedVersion = true;

    public bool IsUnsupportedVersion => !IsSupportedVersion;

    partial void OnIsSupportedVersionChanged(bool value) => OnPropertyChanged(nameof(IsUnsupportedVersion));

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ErrorText), nameof(HasErrors))]
    private int _errorCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WarningText), nameof(HasWarnings))]
    private int _warningCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InfoText))]
    private int _infoCount;

    public string ErrorText => ErrorCount == 1 ? "1 error" : $"{ErrorCount} errors";

    public string WarningText => WarningCount == 1 ? "1 warning" : $"{WarningCount} warnings";

    public string InfoText => InfoCount == 1 ? "1 note" : $"{InfoCount} notes";

    public bool HasErrors => ErrorCount > 0;

    public bool HasWarnings => WarningCount > 0;

    public bool IsValid => Analysis is not null && ErrorCount == 0;

    [ObservableProperty]
    private bool _isProblemsOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasStatus))]
    private string? _statusMessage;

    [ObservableProperty]
    private bool _isStatusError;

    public bool HasStatus => !string.IsNullOrEmpty(StatusMessage);

    [ObservableProperty]
    private bool _isDirty;

    [ObservableProperty]
    private bool _isBusy;

    // ---- loading ----------------------------------------------------------------------------------------------

    /// <summary>Handles OFS_STUDIO_OPEN / OFS_STUDIO_VIEW / OFS_STUDIO_SELECT and a folder passed on the command line.</summary>
    public void ApplyStartupOptions()
    {
        var open = Environment.GetEnvironmentVariable("OFS_STUDIO_OPEN");
#if !__WASM__
        var args = Environment.GetCommandLineArgs().Skip(1).Where(a => !a.StartsWith('-')).ToList();
        if (open is null && args.Count > 0 && Directory.Exists(args[0])) open = args[0];
#endif
        if (string.IsNullOrEmpty(open)) return;

        try
        {
            if (open.StartsWith("sample:", StringComparison.Ordinal)) Load(SampleCatalog.Load(open["sample:".Length..]), $"Sample · {open["sample:".Length..]}");
            else Load(FactoryWorkspace.LoadDirectory(open), open);
        }
        catch (Exception ex)
        {
            ShowMessage($"Could not open {open}: {ex.Message}", true);
            return;
        }

        var view = Environment.GetEnvironmentVariable("OFS_STUDIO_VIEW");
        if (view == "blueprint") ShowBlueprint();
        else if (view?.StartsWith("file:", StringComparison.Ordinal) == true) OpenFile(view["file:".Length..]);
        if (Environment.GetEnvironmentVariable("OFS_STUDIO_SCOPE") is { Length: > 0 } scope) Blueprint.OpenScopeCommand.Execute(scope);
        if (Environment.GetEnvironmentVariable("OFS_STUDIO_SELECT") is { Length: > 0 } sel) Blueprint.Select(sel);
        if (Environment.GetEnvironmentVariable("OFS_STUDIO_PROBLEMS") == "1") IsProblemsOpen = true;
        ClearHistory();
    }

    private void Load(FactoryWorkspace ws, string source)
    {
        _undo.Clear();
        UndoCommand.NotifyCanExecuteChanged();
        Workspace = ws;
        SourceText = source;
        GitHub = Origin(ws);
        if (Changes.IsActive && Changes.Workspace != ws) Changes.Stop();
        Blueprint.ResetScope();
        Reanalyze();
        RebuildExplorer();
        IsProblemsOpen = ErrorCount > 0;
        View = StudioView.Overview;
        SelectExplorer(OverviewId);
        OnPropertyChanged(nameof(HasWorkspace));
    }

    private async Task<bool> ConfirmLeaveAsync()
    {
        if (Workspace is null || !Workspace.Files.Any(f => f.IsDirty) || ConfirmDiscardAsync is null) return true;
        return await ConfirmDiscardAsync($"{Workspace.Files.Count(f => f.IsDirty)} file(s) in '{FactoryName}' have unsaved changes.");
    }

    [RelayCommand]
    private async Task OpenSample(string? id)
    {
        if (id is null || !await ConfirmLeaveAsync()) return;
        var info = SampleCatalog.Samples.First(s => s.Id == id);
        Navigate(() => Load(SampleCatalog.Load(id), $"Sample · {info.Title}"));
        ShowMessage($"Opened the '{info.Title}' sample. It lives in memory: use Save to write it to a folder.");
    }

    [RelayCommand]
    private async Task NewFactory()
    {
        if (!await ConfirmLeaveAsync()) return;
        Navigate(() =>
        {
            Load(SampleCatalog.CreateNew("my-factory"), "New factory (unsaved)");
            ShowBlueprint();
        });
    }

    [RelayCommand]
    private async Task OpenFolder()
    {
        if (!await ConfirmLeaveAsync()) return;
        FactoryWorkspace? ws;
        try
        {
            ws = await WorkspaceStorage.OpenAsync();
        }
        catch (Exception ex)
        {
            ShowMessage($"Could not open the folder: {ex.Message}", true);
            return;
        }

        if (ws is null) return;
        if (ws.FactoryYaml is null)
        {
            ShowMessage($"'{ws.DisplayName}' has no factory.yaml at its root. Pick the folder that contains factory.yaml.", true);
            return;
        }

        var where = ws.RootPath ?? ws.DisplayName;
        Navigate(() => Load(ws, where));
        ShowMessage(WorkspaceStorage.CanPickFolders
            ? $"Loaded {ws.Files.Count} files from {ws.DisplayName}."
            : $"Loaded {ws.Files.Count} files from {ws.DisplayName}. This browser can read folders but not write to them: use Chrome or Edge to save.");
    }

    [RelayCommand]
    private async Task Save()
    {
        if (Workspace is not { } ws) return;
        IsBusy = true;
        try
        {
            StorageFolder? target = null;
            var all = false;
            if (ws.Tag is null && ws.RootPath is null)
            {
                if (!WorkspaceStorage.CanPickFolders)
                {
                    ShowMessage("This browser cannot write to folders. Open OFS Studio in Chrome or Edge to save.", true);
                    return;
                }

                target = await WorkspaceStorage.PickFolderAsync();
                if (target is null) return;
                ws.Tag = target;
                ws.RootPath = string.IsNullOrEmpty(target.Path) ? null : target.Path;
                SourceText = string.IsNullOrEmpty(target.Path) ? target.Name : target.Path;
                all = true;
            }

            var count = await WorkspaceStorage.SaveAsync(ws, target, all);
            ShowMessage(count == 0 ? "Nothing to save." : $"Saved {count} file{(count == 1 ? "" : "s")}.");
            UpdateDirty();
        }
        catch (Exception ex)
        {
            ShowMessage($"Save failed: {ex.Message}", true);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task CloseFactory()
    {
        if (!await ConfirmLeaveAsync()) return;
        Navigate(ClearWorkspace);
    }

    private void ClearWorkspace()
    {
        Workspace = null;
        Analysis = null;
        GitHub = null;
        Changes.Stop();
        Explorer.Clear();
        Problems.Clear();
        ErrorCount = WarningCount = InfoCount = 0;
        IsProblemsOpen = false;
        StatusMessage = null;
        View = StudioView.Welcome;
        OnPropertyChanged(nameof(HasWorkspace));
    }

    // ---- navigation -------------------------------------------------------------------------------------------

    [RelayCommand]
    private void SelectExplorerItem(ExplorerItem? item)
    {
        switch (item?.Kind)
        {
            case ExplorerKind.Overview:
                ShowOverview();
                break;
            case ExplorerKind.Blueprint:
                ShowBlueprint();
                break;
            case ExplorerKind.Changes:
                ShowChanges();
                break;
            case ExplorerKind.File when item.File is not null:
                OpenFile(item.File.Path);
                break;
        }
    }

    [RelayCommand]
    private void ShowLearn() => Navigate(() => View = StudioView.Learn);

    [RelayCommand]
    private void ShowOverview() => Navigate(() =>
    {
        View = StudioView.Overview;
        SelectExplorer(OverviewId);
    });

    [RelayCommand]
    public void ShowBlueprint() => Navigate(() =>
    {
        Blueprint.Refresh();
        View = StudioView.Blueprint;
        SelectExplorer(BlueprintId);
        OnPropertyChanged(nameof(IsInspectorVisible));
    });

    public void OpenFile(string path, int line = 0)
    {
        var file = Workspace?.Get(path);
        if (file is null)
        {
            ShowMessage($"'{path}' is not part of this factory.", true);
            return;
        }

        Navigate(() =>
        {
            if (Document.File != file) Document.Open(file, Analysis);
            View = StudioView.Document;
            SelectExplorer(file.Path);
        });
        if (line > 0) Document.RevealLine(line);
    }

    [RelayCommand]
    private void OpenProblem(ProblemItem? problem)
    {
        if (problem?.Diagnostic.FilePath is not { } path) return;
        OpenFile(path, problem.Diagnostic.Line);
    }

    [RelayCommand]
    private void ToggleProblems() => IsProblemsOpen = !IsProblemsOpen;

    private void SelectExplorer(string id)
    {
        foreach (var e in Explorer) e.IsSelected = e.Id == id;
    }

    // ---- editing ----------------------------------------------------------------------------------------------

    public bool EditFactory(Func<string, string> edit, string description)
    {
        var file = Workspace?.FactoryYaml;
        if (file is null) return false;
        try
        {
            var before = file.Text;
            var updated = edit(before);
            if (updated == before) return true;
            file.Text = updated;
            _undo.Push((file, before, updated));
            UndoCommand.NotifyCanExecuteChanged();
            ShowMessage(description);
            QueueReanalyze();
            return true;
        }
        catch (YamlEditor.EditException ex)
        {
            ShowMessage(ex.Message, true);
            return false;
        }
        catch (Exception ex)
        {
            ShowMessage($"Could not apply the edit: {ex.Message}", true);
            return false;
        }
    }

    private readonly Stack<(FactoryFile File, string Before, string After)> _undo = new();

    private bool CanUndo => _undo.Count > 0;

    /// <summary>Undoes the last edit made in the diagram or the inspector (text typed in the editor has its own undo).</summary>
    [RelayCommand(CanExecute = nameof(CanUndo))]
    private void Undo()
    {
        if (!_undo.TryPop(out var u)) return;
        if (Workspace?.FactoryYaml != u.File || u.File.Text != u.After)
        {
            _undo.Clear();
            ShowMessage("Nothing to undo: factory.yaml was changed in the text editor since.", true);
        }
        else
        {
            u.File.Text = u.Before;
            ShowMessage("Undone.");
            QueueReanalyze();
        }

        UndoCommand.NotifyCanExecuteChanged();
    }

    private void OnDocumentEdited(FactoryFile file)
    {
        UpdateDirty();
        _reanalyzeTimer.Stop();
        _reanalyzeTimer.Start();
    }

    /// <summary>Re-analyzes on the next dispatcher turn so edits made from event handlers return first.</summary>
    private void QueueReanalyze()
    {
        if (_reanalyzeQueued) return;
        _reanalyzeQueued = true;
        _dispatcher.TryEnqueue(() =>
        {
            _reanalyzeQueued = false;
            Reanalyze();
        });
    }

    public void ShowMessage(string message, bool isError = false)
    {
        StatusMessage = message;
        IsStatusError = isError;
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    private void Reanalyze()
    {
        _reanalyzeTimer.Stop();
        if (Workspace is not { } ws) return;
        Analysis = FactoryAnalyzer.Analyze(ws);
        Palette.Reset(Analysis.Model);

        FactoryName = Analysis.Model.Name;
        IsSupportedVersion = Analysis.Model.IsSupportedVersion;
        VersionText = Analysis.Model.SchemaVersion is { } v ? $"schema {v}" : "no schemaVersion";
        ErrorCount = Analysis.ErrorCount;
        WarningCount = Analysis.WarningCount;
        InfoCount = Analysis.Diagnostics.Count(d => d.Severity == Severity.Info);
        OnPropertyChanged(nameof(IsValid));

        Problems.Clear();
        foreach (var d in Analysis.Diagnostics) Problems.Add(new ProblemItem(d));

        if (Changes.IsActive && Changes.Workspace == ws)
        {
            var count = Changes.Count;
            Changes.Update(Analysis.Model);
            if (count != Changes.Count) RebuildExplorer();
        }

        UpdateExplorerBadges();
        UpdateDirty();
        Overview.Refresh();
        Blueprint.Refresh();
        Document.Reload(Analysis);
        OnPropertyChanged(nameof(IsInspectorVisible));
    }

    private void UpdateDirty()
    {
        IsDirty = Workspace?.Files.Any(f => f.IsDirty) == true;
        Document.IsDirty = Document.File?.IsDirty == true;
        foreach (var e in Explorer)
        {
            if (e.File is { } f) e.IsDirty = f.IsDirty;
        }
    }

    // ---- explorer ---------------------------------------------------------------------------------------------

    private void RebuildExplorer()
    {
        Explorer.Clear();
        if (Workspace is not { } ws) return;
        if (Changes.IsActive)
        {
            Explorer.Add(new ExplorerItem(ChangesId, ExplorerKind.Changes, "Changes", Glyphs.Compare, detail: Changes.Count.ToString()));
        }

        Explorer.Add(new ExplorerItem(OverviewId, ExplorerKind.Overview, "Overview", Glyphs.Overview));
        Explorer.Add(new ExplorerItem(BlueprintId, ExplorerKind.Blueprint, "Blueprint", Glyphs.Blueprint));

        var model = Analysis?.Model;
        var files = ws.Files.OrderBy(f => f.Path, StringComparer.Ordinal).ToList();

        void Section(string title, IEnumerable<FactoryFile> items, Func<FactoryFile, string?>? detail = null, Func<FactoryFile, int>? indent = null, Func<FactoryFile, string>? label = null)
        {
            var list = items.ToList();
            if (list.Count == 0) return;
            Explorer.Add(new ExplorerItem("#h-" + title, ExplorerKind.Header, title.ToUpperInvariant(), "", detail: list.Count.ToString()));
            foreach (var f in list)
            {
                Explorer.Add(new ExplorerItem(f.Path, ExplorerKind.File, label?.Invoke(f) ?? f.Name ?? f.FileName, DocumentViewModel.GlyphFor(f.Kind),
                    indent?.Invoke(f) ?? 0, f, detail?.Invoke(f)));
            }
        }

        Section("Factory", files.Where(f => f.Kind is FileKind.Factory or FileKind.Readme), label: f => f.FileName);
        Section("Stage prompts", files.Where(f => f.Kind == FileKind.StagePrompt), label: f => f.FileName);

        // Workers with their skills nested underneath.
        var workers = files.Where(f => f.Kind == FileKind.Worker).ToList();
        var workerSkills = files.Where(f => f.Kind == FileKind.WorkerSkill).ToList();
        Section("Workers",
            workers.SelectMany(w => workerSkills.Where(s => s.Group == w.Name).Prepend(w))
                .Concat(workerSkills.Where(s => workers.All(w => w.Name != s.Group))),
            detail: f => f.Kind == FileKind.Worker && model?.Workers.TryGetValue(f.Name ?? "", out var wm) == true && wm.EffectiveRole != "custom" ? wm.EffectiveRole : null,
            indent: f => f.Kind == FileKind.WorkerSkill ? 1 : 0,
            label: f => f.Kind == FileKind.WorkerSkill ? $"skill · {f.Name}" : f.Name ?? f.FileName);
        Section("Automations", files.Where(f => f.Kind == FileKind.Automation));
        Section("Runners", files.Where(f => f.Kind is FileKind.Runner or FileKind.Router));
        Section("Webhooks", files.Where(f => f.Kind == FileKind.Webhook));
        Section("Scorers", files.Where(f => f.Kind == FileKind.Scorer));
        var suites = files.Where(f => f.Kind == FileKind.BenchmarkSuite).ToList();
        var tasks = files.Where(f => f.Kind == FileKind.BenchmarkTask).ToList();
        Section("Benchmarks",
            suites.SelectMany(s => tasks.Where(t => t.Group == s.Name).Prepend(s)).Concat(tasks.Where(t => suites.All(s => s.Name != t.Group))),
            indent: f => f.Kind == FileKind.BenchmarkTask ? 1 : 0,
            label: f => f.Kind == FileKind.BenchmarkTask ? $"task · {f.Name}" : f.Name ?? f.FileName);
        Section("Skills", files.Where(f => f.Kind is FileKind.Skill or FileKind.SkillAsset), label: f => f.Kind == FileKind.Skill ? f.Name ?? f.FileName : f.Path["skills/".Length..]);
        Section("Imports", files.Where(f => f.Kind == FileKind.Import), label: f => "@" + (f.Name ?? f.FileName));
        Section("Other files", files.Where(f => f.Kind == FileKind.Other), label: f => f.Path);
        SelectExplorer(View switch
        {
            StudioView.Changes => ChangesId,
            StudioView.Blueprint => BlueprintId,
            StudioView.Document => Document.File?.Path ?? "",
            _ => OverviewId,
        });
        UpdateExplorerBadges();
        UpdateDirty();
    }

    private void UpdateExplorerBadges()
    {
        if (Analysis is not { } a) return;
        if (Workspace is { } ws && Explorer.Count > 0 && Explorer.Count(e => e.File is not null) != ws.Files.Count)
        {
            RebuildExplorer();
            return;
        }

        foreach (var e in Explorer)
        {
            switch (e.Kind)
            {
                case ExplorerKind.File:
                    var diags = a.For(e.File!.Path).ToList();
                    e.ErrorCount = diags.Count(d => d.Severity == Severity.Error);
                    e.WarningCount = diags.Count(d => d.Severity == Severity.Warning);
                    break;
                case ExplorerKind.Blueprint when a.Model.Blueprint is { } bp:
                    var bpd = a.For("factory.yaml").Where(d => DiagnosticMatch.InScope(d, bp.Root)).ToList();
                    e.ErrorCount = bpd.Count(d => d.Severity == Severity.Error);
                    e.WarningCount = bpd.Count(d => d.Severity == Severity.Warning);
                    break;
            }
        }
    }
}
