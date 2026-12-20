using System.Collections.ObjectModel;
using System.Windows.Input;
using Microsoft.UI.Xaml.Media;
using Ofs.Core.Compare;
using Ofs.Core.Graph;
using Ofs.Core.Model;
using Ofs.Core.Workspace;
using OfsStudio.Services;

namespace OfsStudio.ViewModels;

public enum ChangesPane
{
    Nothing,
    Diagram,
    File,
}

/// <summary>A line of the list of changes: a group title, or one change.</summary>
[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class ChangeRow : ObservableObject
{
    private ChangeRow(string title)
    {
        Title = title;
        IsHeader = true;
    }

    private ChangeRow(ChangeItem item)
    {
        Item = item;
        Title = item.Title;
        Detail = item.Detail;
        Mark = DiffMarks.From(item.Kind);
    }

    public static ChangeRow Header(string group, int count) => new(group) { Count = count.ToString() };

    public static ChangeRow For(ChangeItem item) => new(item);

    public ChangeItem? Item { get; }

    public bool IsHeader { get; }

    public bool IsEntry => !IsHeader;

    public string Title { get; }

    public string? Detail { get; }

    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    public string Count { get; private init; } = "";

    public DiffMark Mark { get; }

    public string Sign => Mark switch { DiffMark.Added => "+", DiffMark.Removed => "−", _ => "" };

    /// <summary>A changed item gets a dot rather than a sign.</summary>
    public bool IsDot => Mark is DiffMark.Changed or DiffMark.ChangedInside;

    public string SignName => Mark switch { DiffMark.Added => "added", DiffMark.Removed => "removed", _ => "changed" };

    public Brush SignBrush => WorkerPalette.Resource(DiffMarks.BrushKey(Mark));

    public Brush SignTint => WorkerPalette.Resource(DiffMarks.TintKey(Mark));

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>One line of a file's text changes.</summary>
[Microsoft.UI.Xaml.Data.Bindable]
public sealed class DiffLineRow(DiffLine line)
{
    public string OldNumber { get; } = line.OldLine > 0 && line.Kind != DiffLineKind.Added ? line.OldLine.ToString() : "";

    public string NewNumber { get; } = line.NewLine > 0 && line.Kind != DiffLineKind.Removed ? line.NewLine.ToString() : "";

    public string Sign { get; } = line.Kind switch { DiffLineKind.Added => "+", DiffLineKind.Removed => "−", _ => " " };

    public string Text { get; } = line.Text;

    public bool IsSkipped { get; } = line.Kind == DiffLineKind.Skipped;

    public bool IsLine => !IsSkipped;

    public Brush Background { get; } = line.Kind switch
    {
        DiffLineKind.Added => WorkerPalette.Resource("DiffAddedTintBrush"),
        DiffLineKind.Removed => WorkerPalette.Resource("DiffRemovedTintBrush"),
        DiffLineKind.Skipped => WorkerPalette.Resource("SurfaceVariantBrush"),
        _ => new SolidColorBrush(Microsoft.UI.Colors.Transparent),
    };

    public Brush SignBrush { get; } = line.Kind switch
    {
        DiffLineKind.Added => WorkerPalette.Resource("DiffAddedBrush"),
        DiffLineKind.Removed => WorkerPalette.Resource("DiffRemovedBrush"),
        _ => WorkerPalette.Resource("OnSurfaceVariantBrush"),
    };
}

/// <summary>Something the selected stage uses that changed, with a way to see the change.</summary>
[Microsoft.UI.Xaml.Data.Bindable]
public sealed class RelatedRow(RelatedChange change, ICommand open)
{
    public string Text { get; } = change.Text;

    public string FilePath { get; } = change.FilePath;

    public ICommand OpenCommand { get; } = open;
}

/// <summary>A value before and after, in the panel of the selected stage.</summary>
[Microsoft.UI.Xaml.Data.Bindable]
public sealed class FieldRow(string field, string? before, string? after)
{
    public string Field { get; } = field;

    public string Before { get; } = before ?? "";

    public string After { get; } = after ?? "";

    public bool HasBefore => before is not null;

    public bool HasAfter => after is not null;
}

/// <summary>
/// The comparison of the open factory (with any unsaved edits) and another version of it: a list of changes, the
/// blueprint with every change marked on it, and the text changes of each file.
/// </summary>
[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class ChangesViewModel(IStudioHost host) : ObservableObject
{
    private FactoryModel? _before;
    private FactoryComparison? _comparison;
    private ScopeComparison? _scope;

    /// <summary>The factory being compared (a comparison ends when another one is opened).</summary>
    public FactoryWorkspace? Workspace { get; private set; }

    /// <summary>The branch picked to compare with.</summary>
    public string BaseRef { get; private set; } = "";

    public bool IsActive => _comparison is not null;

    public int Count => _comparison?.Items.Count ?? 0;

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    private string? _note;

    public bool HasNote => !string.IsNullOrEmpty(Note);

    [ObservableProperty]
    private string _countText = "";

    public ObservableCollection<ChangeRow> Rows { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDiagram), nameof(IsFile), nameof(IsNothing), nameof(CanShowText), nameof(CanShowDiagramInstead))]
    private ChangesPane _pane;

    public bool IsDiagram => Pane == ChangesPane.Diagram;

    public bool IsFile => Pane == ChangesPane.File;

    public bool IsNothing => Pane == ChangesPane.Nothing;

    public bool CanShowText => IsDiagram;

    public bool CanShowDiagramInstead => IsFile && _comparison?.Blueprint is not null;

    // ---- the diagram ----

    [ObservableProperty]
    private BlueprintGraph? _graph;

    [ObservableProperty]
    private string? _selectedId;

    [ObservableProperty]
    private string _scopeSummary = "";

    public ObservableCollection<BreadcrumbItem> Breadcrumbs { get; } = [];

    // ---- a file ----

    [ObservableProperty]
    private string _filePath = "";

    [ObservableProperty]
    private string _fileSummary = "";

    public ObservableCollection<DiffLineRow> Lines { get; } = [];

    // ---- the selected stage ----

    [ObservableProperty]
    private bool _hasDetail;

    [ObservableProperty]
    private string _detailTitle = "";

    [ObservableProperty]
    private string _detailText = "";

    public ObservableCollection<FieldRow> DetailFields { get; } = [];

    public bool HasDetailFields => DetailFields.Count > 0;

    /// <summary>What the selected stage uses that changed (its worker, skills, runner, prompt file, automations).</summary>
    public ObservableCollection<RelatedRow> DetailRelated { get; } = [];

    public bool HasDetailRelated => DetailRelated.Count > 0;

    public void Start(FactoryModel before, FactoryModel after, string baseRef, string title, string? note, FactoryWorkspace workspace)
    {
        _before = before;
        Workspace = workspace;
        BaseRef = baseRef;
        Title = title;
        Note = note;
        _comparison = FactoryComparison.Compare(before, after);
        _scope = null;
        RebuildRows();

        // The chart first, whenever there is one: even a change to a worker or a skill shows where it lands.
        var first = Rows.FirstOrDefault(r => r.IsEntry);
        if (first is null) Pane = ChangesPane.Nothing;
        else if (_comparison.Blueprint is not null) ShowScope(null);
        else SelectRow(first);
        OnPropertyChanged(nameof(IsActive));
    }

    /// <summary>Compares again after an edit, staying on the same level or file.</summary>
    public void Update(FactoryModel after)
    {
        if (_before is null || _comparison is null) return;
        var selectedTitle = Rows.FirstOrDefault(r => r.IsSelected)?.Title;
        _comparison = FactoryComparison.Compare(_before, after);
        RebuildRows();
        if (Rows.FirstOrDefault(r => r.IsEntry && r.Title == selectedTitle) is { } row) row.IsSelected = true;
        switch (Pane)
        {
            case ChangesPane.Diagram:
                var keep = SelectedId;
                ShowScope(_scope?.Path);
                SelectedId = keep is not null && Graph?.Nodes.ContainsKey(keep) == true ? keep : null;
                break;
            case ChangesPane.File:
                ShowFile(FilePath);
                break;
        }
    }

    public void Stop()
    {
        _before = null;
        _comparison = null;
        _scope = null;
        Workspace = null;
        Rows.Clear();
        Graph = null;
        Lines.Clear();
        Pane = ChangesPane.Nothing;
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(Count));
    }

    private void RebuildRows()
    {
        Rows.Clear();
        var items = _comparison!.Items;
        foreach (var group in items.GroupBy(i => i.Group))
        {
            Rows.Add(ChangeRow.Header(group.Key, group.Count()));
            foreach (var item in group) Rows.Add(ChangeRow.For(item));
        }

        CountText = items.Count switch { 0 => "no changes", 1 => "1 change", var n => $"{n} changes" };
        OnPropertyChanged(nameof(Count));
    }

    [RelayCommand]
    private void SelectRow(ChangeRow? row)
    {
        if (row?.Item is not { } item || _comparison is null) return;
        foreach (var r in Rows) r.IsSelected = r == row;
        if (item.ScopePath is { } path && _comparison.Scope(path) is not null)
        {
            ShowScope(path);
            SelectedId = item.Stage ?? (item.Title.StartsWith("Added a blueprint", StringComparison.Ordinal) ? null : LayoutNode.StartId);
        }
        else if (item.FilePath is { } file)
        {
            ShowFile(file);
        }
    }

    // ---- diagram ----

    private void ShowScope(object[]? path)
    {
        if (_comparison?.Scope(path) is not { } scope)
        {
            Pane = ChangesPane.Nothing;
            return;
        }

        var sameScope = _scope is not null && _scope.Path.SequenceEqual(scope.Path);
        _scope = scope;
        if (!sameScope) SelectedId = null;
        Graph = GraphBuilder.Build(scope.Merged, host.Palette, OpenScopeCommand, comparison: scope,
            automations: Automations(scope), openAutomation: ShowChangedFileCommand);

        Breadcrumbs.Clear();
        var chain = new List<ScopeComparison>();
        for (var s = scope; s is not null; s = s.Parent) chain.Insert(0, s);
        for (var i = 0; i < chain.Count; i++)
        {
            Breadcrumbs.Add(new BreadcrumbItem(i == 0 ? "Blueprint" : chain[i].Title, chain[i].Merged, i == chain.Count - 1, NavigateToCommand));
        }

        var stages = scope.Stages.Values.ToList();
        var parts = new List<string>();
        void Part(int n, string what)
        {
            if (n > 0) parts.Add($"{n} {what}");
        }

        Part(stages.Count(s => s.Kind == ChangeKind.Added), "new");
        Part(stages.Count(s => s.Kind == ChangeKind.Removed), "removed");
        Part(stages.Count(s => s.Kind == ChangeKind.Changed && s.Fields.Count > 0), "changed");
        var paths = scope.Edges.Count(e => !scope.IsImplied(e));
        Part(paths, paths == 1 ? "path changed" : "paths changed");
        var related = Graph.Nodes.Values.Count(n => n.Diff == DiffMark.Affected);
        Part(related, related == 1 ? "uses something that changed" : "use something that changed");
        if (scope.Parent is null) Part(_comparison.SharedSkills.Count, _comparison.SharedSkills.Count == 1 ? "shared skill changed" : "shared skills changed");
        ScopeSummary = parts.Count == 0 ? "No changes on this level" : string.Join(" · ", parts);
        Pane = ChangesPane.Diagram;
        UpdateDetail();
    }

    [RelayCommand]
    private void OpenScope(string? stageName)
    {
        if (stageName is null || _scope?.Merged.Find(stageName)?.Nested is not { } nested) return;
        ShowScope(nested.Path);
    }

    [RelayCommand]
    private void NavigateTo(BreadcrumbItem? item)
    {
        if (item is null || item.IsLast) return;
        var child = _scope;
        while (child?.Parent is { } p && !p.Path.SequenceEqual(item.Scope.Path)) child = p;
        ShowScope(item.Scope.Path);
        if (child?.Merged.Owner is { } owner) SelectedId = owner.Name;
    }

    [RelayCommand]
    private void ShowDiagram()
    {
        foreach (var r in Rows) r.IsSelected = false;
        ShowScope(_scope?.Path);
    }

    [RelayCommand]
    private void ShowFactoryText() => ShowFile("factory.yaml");

    /// <summary>The automations of both versions that start work at this level, each marked new, removed or changed.</summary>
    private List<AutomationEntry> Automations(ScopeComparison scope)
    {
        var c = _comparison!;
        var all = c.After.Automations.Concat(c.Before.Automations.Where(b => c.After.Automations.All(a => a.Path != b.Path)));
        return AutomationEntry.For(scope.Merged, all, c.After.Foreman?.Name ?? c.Before.Foreman?.Name,
            mark: a => c.File(a.Path) is { } f ? DiffMarks.From(f.Kind) : DiffMark.None);
    }

    partial void OnSelectedIdChanged(string? value)
    {
        if (Graph is not null)
        {
            foreach (var n in Graph.Nodes.Values) n.IsSelected = n.Id == value;
        }

        UpdateDetail();
    }

    private void UpdateDetail()
    {
        DetailFields.Clear();
        DetailRelated.Clear();
        var scope = _scope;
        var id = SelectedId;
        if (scope is null || id is null || id == LayoutNode.EndId || !IsDiagram)
        {
            HasDetail = false;
            OnPropertyChanged(nameof(HasDetailFields));
            OnPropertyChanged(nameof(HasDetailRelated));
            return;
        }

        if (Graph?.Nodes.GetValueOrDefault(id)?.Automation is { } automation)
        {
            DetailTitle = automation.Title;
            var file = _comparison?.File(automation.Path);
            var starts = automation.StartsText(scope.Merged);
            DetailText = file?.Kind switch
            {
                null => $"No changes to this automation. {starts}.",
                ChangeKind.Added => $"New automation. {starts}.",
                ChangeKind.Removed => $"Removed. {starts.Replace("Starts", "It started", StringComparison.Ordinal)}.",
                _ => $"This automation changed. {starts}.",
            };
            if (file is not null)
            {
                var verb = file.Kind switch { ChangeKind.Added => "is new", ChangeKind.Removed => "was removed", _ => "changed" };
                DetailRelated.Add(new RelatedRow(new RelatedChange("Automation", $"Its file {verb}", file.Path), ShowChangedFileCommand));
            }

            HasDetail = true;
            OnPropertyChanged(nameof(HasDetailFields));
            OnPropertyChanged(nameof(HasDetailRelated));
            return;
        }

        string key;
        if (id == LayoutNode.StartId)
        {
            key = FactoryComparison.StartKey;
            DetailTitle = "Start";
            if (scope.LeadWorker is { } lead) DetailFields.Add(new FieldRow("Lead worker", lead.Before, lead.After));
            DetailText = scope.LeadWorker is null ? "" : "The worker that leads this level changed.";
        }
        else
        {
            key = id;
            var stage = scope.Merged.Find(id);
            DetailTitle = stage?.Title ?? id;
            var change = scope.StageState(id);
            switch (change?.Kind)
            {
                case null:
                    DetailText = scope.Related(id).Count > 0 ? "The stage is the same, but what it uses changed:" : "No changes to this stage.";
                    break;
                case ChangeKind.Added:
                    DetailText = $"New stage{(stage?.Worker is { } w ? $", done by {w}" : "")}.";
                    break;
                case ChangeKind.Removed:
                    DetailText = $"Removed{(stage?.Worker is { } rw ? $" (it was done by {rw})" : "")}.";
                    break;
                default:
                    var n = change.Fields.Count;
                    DetailText = (n == 0 ? "" : n == 1 ? "1 change" : $"{n} changes")
                        + (change.InsideCount > 0 ? $"{(n == 0 ? "" : ", and ")}{change.InsideCount} inside: press Open on it to see them" : "")
                        + ".";
                    foreach (var f in change.Fields)
                    {
                        // Long texts (prompts, descriptions) usually change by a few words: show just those.
                        var (before, after) = f is { Before: { Length: > 80 } b, After: { Length: > 80 } a } ? TextDiff.Excerpt(b, a) : (f.Before, f.After);
                        DetailFields.Add(new FieldRow(f.Field, before, after));
                    }
                    break;
            }
        }

        foreach (var e in scope.Edges.Where(e => e.From == key && !scope.IsImplied(e)))
        {
            var to = e.Target == "end" ? "End" : scope.Merged.Find(e.Target)?.Title ?? e.Target;
            var label = $"Path to {to}";
            DetailFields.Add(e.Kind switch
            {
                ChangeKind.Added => new FieldRow(label, null, e.WhenAfter ?? "always"),
                ChangeKind.Removed => new FieldRow(label, e.WhenBefore ?? "always", null),
                _ => new FieldRow(label, e.WhenBefore ?? "always", e.WhenAfter ?? "always"),
            });
        }

        foreach (var r in scope.Related(key)) DetailRelated.Add(new RelatedRow(r, ShowChangedFileCommand));
        if (key == FactoryComparison.StartKey && scope.LeadWorker is null && DetailRelated.Count > 0) DetailText = "The worker that leads this level, or what it uses, changed:";

        if (DetailText.Length == 0 && DetailFields.Count == 0 && DetailRelated.Count == 0) DetailText = "No changes here.";
        HasDetail = true;
        OnPropertyChanged(nameof(HasDetailFields));
        OnPropertyChanged(nameof(HasDetailRelated));
    }

    /// <summary>Shows the text changes of a file the selected stage uses, keeping the list's selection in step.</summary>
    [RelayCommand]
    private void ShowChangedFile(string? path)
    {
        if (path is null) return;
        foreach (var r in Rows) r.IsSelected = r.Item?.FilePath == path && r.Item.ScopePath is null;
        ShowFile(path);
    }

    // ---- file text ----

    private void ShowFile(string path)
    {
        Lines.Clear();
        FilePath = path;
        var change = _comparison?.File(path);
        if (change is null)
        {
            FileSummary = "No changes";
        }
        else
        {
            var lines = TextDiff.Lines(change.Before, change.After);
            foreach (var l in lines) Lines.Add(new DiffLineRow(l));
            var added = lines.Count(l => l.Kind == DiffLineKind.Added);
            var removed = lines.Count(l => l.Kind == DiffLineKind.Removed);
            FileSummary = change.Kind switch
            {
                ChangeKind.Added => $"New file · {added} lines",
                ChangeKind.Removed => $"Removed file · {removed} lines",
                _ => $"+{added} −{removed} lines",
            };
        }

        Pane = ChangesPane.File;
        HasDetail = false;
    }
}
