using System.Collections.ObjectModel;
using Microsoft.UI.Xaml.Media;
using Ofs.Core;
using Ofs.Core.Workspace;

namespace OfsStudio.ViewModels;

/// <summary>
/// The left menu: the factory's pages (Overview, Blueprint, and Changes while comparing), then its contents in a few
/// sections that start closed: Workers, Automations, Runners, Skills, More, and Source files for the raw files.
/// </summary>
public sealed partial class MainViewModel
{
    private readonly List<(ExplorerItem Header, List<ExplorerItem> Items)> _sections = [];
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);

    /// <summary>Overview, Blueprint, and Changes while comparing.</summary>
    public ObservableCollection<ExplorerItem> Pages { get; } = [];

    /// <summary>The lines of the open sections, as shown.</summary>
    public ObservableCollection<ExplorerItem> Explorer { get; } = [];

    /// <summary>
    /// Text typed in the search box: shows only the files whose name or path contains it, then, from two characters,
    /// the lines of the factory's own files that contain it.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExplorerFilter))]
    private string _explorerFilter = "";

    public bool HasExplorerFilter => !string.IsNullOrWhiteSpace(ExplorerFilter);

    partial void OnExplorerFilterChanged(string value) => ShowSections();

    [RelayCommand]
    private void ClearExplorerFilter() => ExplorerFilter = "";

    private IEnumerable<ExplorerItem> AllExplorerItems => Pages.Concat(_sections.SelectMany(s => s.Items.Prepend(s.Header)));

    /// <summary>A new factory starts with every section closed and no filter.</summary>
    private void ResetExplorer()
    {
        _expanded.Clear();
        ExplorerFilter = "";
    }

    private void ClearExplorer()
    {
        Pages.Clear();
        _sections.Clear();
        Explorer.Clear();
    }

    private void RebuildExplorer()
    {
        ClearExplorer();
        if (Workspace is not { } ws) return;
        if (Changes.IsActive) Pages.Add(new ExplorerItem(ChangesId, ExplorerKind.Changes, "Changes", Glyphs.Compare, detail: Changes.Count.ToString()));
        Pages.Add(new ExplorerItem(OverviewId, ExplorerKind.Overview, "Overview", Glyphs.Overview));
        Pages.Add(new ExplorerItem(BlueprintId, ExplorerKind.Blueprint, "Blueprint", Glyphs.Blueprint));

        var model = Analysis?.Model;
        var files = ws.Files.OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        List<FactoryFile> Of(params FileKind[] kinds) => files.Where(f => kinds.Contains(f.Kind)).ToList();

        // Workers, each with its own skills underneath, in the worker's color from the blueprint.
        var workers = Of(FileKind.Worker);
        var workerSkills = Of(FileKind.WorkerSkill);
        Section("Workers", Glyphs.Workers, items =>
        {
            foreach (var w in workers)
            {
                var name = w.Name ?? w.FileName;
                var role = model?.Workers.TryGetValue(name, out var wm) == true ? wm.EffectiveRole : null;
                items.Add(Entry(w, "Workers", name, dot: Palette.BrushFor(name), tooltip: role is null or "custom" ? w.Path : $"Role: {role}\n{w.Path}"));
                foreach (var sk in workerSkills.Where(s => s.Group == w.Name)) items.Add(Entry(sk, "Workers", sk.Name ?? sk.FileName, 1));
            }

            foreach (var sk in workerSkills.Where(s => workers.All(w => w.Name != s.Group))) items.Add(Entry(sk, "Workers", sk.Path, 0));
        });

        Section("Automations", Glyphs.Automation, items =>
        {
            foreach (var f in Of(FileKind.Automation))
            {
                var title = model?.Automations.FirstOrDefault(a => a.Path == f.Path)?.Title;
                items.Add(Entry(f, "Automations", f.Name ?? f.FileName, tooltip: title is null ? f.Path : $"{title}\n{f.Path}"));
            }
        });

        Section("Runners", Glyphs.Runner, items =>
        {
            foreach (var f in Of(FileKind.Runner, FileKind.Router)) items.Add(Entry(f, "Runners", f.Name ?? f.FileName));
        });

        // Shared skills, with the files that come with each one underneath.
        var skills = Of(FileKind.Skill);
        var assets = Of(FileKind.SkillAsset);
        Section("Skills", Glyphs.Skill, items =>
        {
            foreach (var s in skills)
            {
                items.Add(Entry(s, "Skills", s.Name ?? s.FileName));
                var folder = s.Path[..(s.Path.LastIndexOf('/') + 1)];
                foreach (var a in assets.Where(a => a.Path.StartsWith(folder, StringComparison.Ordinal))) items.Add(Entry(a, "Skills", a.Path[folder.Length..], 1));
            }

            foreach (var a in assets.Where(a => skills.All(s => !a.Path.StartsWith(s.Path[..(s.Path.LastIndexOf('/') + 1)], StringComparison.Ordinal))))
                items.Add(Entry(a, "Skills", a.Path["skills/".Length..]));
        });

        // Less common parts, each under a small label.
        Section("More", Glyphs.Info, items =>
        {
            Group(items, "More", "Webhooks", Of(FileKind.Webhook));
            Group(items, "More", "Scorers", Of(FileKind.Scorer));
            var suites = Of(FileKind.BenchmarkSuite);
            var tasks = Of(FileKind.BenchmarkTask);
            if (suites.Count + tasks.Count > 0)
            {
                items.Add(Caption("More", "Benchmarks"));
                foreach (var s in suites)
                {
                    items.Add(Entry(s, "More", s.Name ?? s.FileName));
                    foreach (var t in tasks.Where(t => t.Group == s.Name)) items.Add(Entry(t, "More", t.Name ?? t.FileName, 1));
                }

                foreach (var t in tasks.Where(t => suites.All(s => s.Name != t.Group))) items.Add(Entry(t, "More", t.Name ?? t.FileName));
            }

            Group(items, "More", "Imports", Of(FileKind.Import), f => "@" + (f.Name ?? f.FileName));
        });

        // The files as written: Overview and Blueprint already show what is in them.
        Section("Source files", Glyphs.Document, items =>
        {
            foreach (var f in Of(FileKind.Factory).Concat(Of(FileKind.Readme))) items.Add(Entry(f, "Source files", f.FileName));
            Group(items, "Source files", "Stage prompts", Of(FileKind.StagePrompt), f => f.Path);
            Group(items, "Source files", "Other files", Of(FileKind.Other), f => f.Path);
        });

        // Files of the parts borrowed from shared sources, read-only, under the source they come from.
        // workers/foreman/worker.md reads "foreman", runners/linux.yaml "linux"; the tooltip has the path.
        Section("Borrowed", Glyphs.Import, items =>
        {
            foreach (var shared in model?.Shared.Values ?? Enumerable.Empty<Ofs.Core.Sharing.SharedImport>())
            {
                var borrowed = shared.Files.OrderBy(f => f.SourcePath, StringComparer.Ordinal).ToList();
                if (borrowed.Count == 0) continue;
                items.Add(Caption("Borrowed", $"From {shared.Alias} · {shared.Title}"));
                foreach (var f in borrowed)
                    items.Add(Entry(f, "Borrowed", BorrowedLabel(f.SourcePath), tooltip: $"Borrowed from {shared.Source.Slug}, read-only\n{f.SourcePath}"));
            }
        });

        ShowSections();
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

    private void Section(string title, string glyph, Action<List<ExplorerItem>> fill)
    {
        var items = new List<ExplorerItem>();
        fill(items);
        var count = items.Count(i => i.IsEntry && i.Indent == 0);
        if (count == 0) return;
        _sections.Add((new ExplorerItem("#h-" + title, ExplorerKind.Header, title, glyph, detail: count.ToString()) { Section = title }, items));
    }

    private static ExplorerItem Entry(FactoryFile f, string section, string label, int indent = 0, Brush? dot = null, string? tooltip = null) =>
        new(f.Path, ExplorerKind.File, label, DocumentViewModel.GlyphFor(f.Kind), indent, f) { Section = section, Dot = dot, Tooltip = tooltip ?? f.Path };

    private static ExplorerItem Caption(string section, string label) =>
        new($"#c-{section}-{label}", ExplorerKind.Caption, label, "") { Section = section };

    private static void Group(List<ExplorerItem> items, string section, string caption, List<FactoryFile> files, Func<FactoryFile, string>? label = null)
    {
        if (files.Count == 0) return;
        items.Add(Caption(section, caption));
        foreach (var f in files) items.Add(Entry(f, section, label?.Invoke(f) ?? f.Name ?? f.FileName));
    }

    /// <summary>The lines last listed under "Text in files".</summary>
    private TextSearchResult _textResult = TextSearchResult.None;

    /// <summary>Lays out the open sections, or, while searching, every file whose name matches and every matching line.</summary>
    private void ShowSections()
    {
        Explorer.Clear();
        var filter = ExplorerFilter.Trim();
        _textResult = filter.Length == 0 || Workspace is not { } ws ? TextSearchResult.None : TextSearch.Find(ws.Files, filter);
        foreach (var (header, items) in _sections)
        {
            if (filter.Length == 0)
            {
                header.IsExpanded = _expanded.Contains(header.Section!);
                Explorer.Add(header);
                if (header.IsExpanded)
                {
                    foreach (var i in items) Explorer.Add(i);
                }

                continue;
            }

            var shown = new List<ExplorerItem>();
            ExplorerItem? caption = null;
            foreach (var i in items)
            {
                if (i.IsCaption)
                {
                    caption = i;
                    continue;
                }

                if (!Matches(i, filter)) continue;
                if (caption is not null)
                {
                    shown.Add(caption);
                    caption = null;
                }

                shown.Add(i);
            }

            if (shown.Count == 0) continue;
            header.IsExpanded = true;
            Explorer.Add(header);
            foreach (var i in shown) Explorer.Add(i);
        }

        if (filter.Length > 0) ShowTextMatches(_textResult);
        if (filter.Length > 0 && Explorer.Count == 0) Explorer.Add(new ExplorerItem("#empty", ExplorerKind.Empty, $"Nothing matches “{filter}”", ""));
    }

    /// <summary>The "Text in files" section: each file with matching lines, then its lines with their numbers.</summary>
    private void ShowTextMatches(TextSearchResult result)
    {
        if (result.IsEmpty) return;
        Explorer.Add(new ExplorerItem("#h-text", ExplorerKind.TextHeader, "Text in files", Glyphs.Search, detail: result.Summary));
        foreach (var group in result.Matches.GroupBy(m => m.File))
        {
            var file = group.Key;
            Explorer.Add(new ExplorerItem("#t-" + file.Path, ExplorerKind.TextFile, file.Path, DocumentViewModel.GlyphFor(file.Kind), file: file) { Tooltip = file.Path });
            foreach (var m in group)
            {
                Explorer.Add(new ExplorerItem($"#t-{file.Path}:{m.Line}", ExplorerKind.TextLine, m.Text, "", file: file)
                {
                    Line = m.Line,
                    Tooltip = $"{file.Path}, line {m.Line}\n{m.Text}",
                });
            }
        }

        if (result.IsTruncated) Explorer.Add(new ExplorerItem("#t-more", ExplorerKind.Note, $"Showing the first {result.Matches.Count} lines", ""));
    }

    /// <summary>After an edit, lists the matching lines again if they changed, so unsaved text is found too.</summary>
    private void RefreshTextMatches()
    {
        if (!HasExplorerFilter || Workspace is not { } ws) return;
        var result = TextSearch.Find(ws.Files, ExplorerFilter);
        if (result.LineCount == _textResult.LineCount && result.FileCount == _textResult.FileCount
            && result.Matches.Select(m => (m.File, m.Line, m.Text)).SequenceEqual(_textResult.Matches.Select(m => (m.File, m.Line, m.Text)))) return;
        ShowSections();
    }

    private static bool Matches(ExplorerItem item, string filter) =>
        item.Label.Contains(filter, StringComparison.OrdinalIgnoreCase) || item.File?.Path.Contains(filter, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Opens or closes a section in place, so the list keeps its scroll position.</summary>
    private void ToggleSection(ExplorerItem header)
    {
        if (HasExplorerFilter || header.Section is not { } key) return;
        SetExpanded(header, !_expanded.Contains(key));
    }

    private void SetExpanded(ExplorerItem header, bool expand)
    {
        var key = header.Section!;
        var items = _sections.First(s => s.Header == header).Items;
        var at = Explorer.IndexOf(header);
        if (expand == _expanded.Contains(key) || at < 0) return;

        if (expand)
        {
            _expanded.Add(key);
            for (var i = 0; i < items.Count; i++) Explorer.Insert(at + 1 + i, items[i]);
        }
        else
        {
            _expanded.Remove(key);
            for (var i = 0; i < items.Count; i++) Explorer.RemoveAt(at + 1);
        }

        header.IsExpanded = expand;
    }

    /// <summary>Marks the current page or file, opening its section if it is closed.</summary>
    private void SelectExplorer(string id)
    {
        foreach (var e in AllExplorerItems) e.IsSelected = e.Id == id;
        if (HasExplorerFilter) return;
        foreach (var (header, items) in _sections)
        {
            if (!header.IsExpanded && items.Any(i => i.Id == id)) SetExpanded(header, true);
        }
    }

    private void UpdateExplorerBadges()
    {
        if (Analysis is not { } a) return;
        var listed = _sections.SelectMany(s => s.Items).Where(i => i.File is not null).ToList();
        if (Workspace is { } ws && _sections.Count + Pages.Count > 0
            && (listed.Count(i => !i.File!.IsBorrowed) != ws.Files.Count || listed.Count(i => i.File!.IsBorrowed) != a.Model.BorrowedFiles.Count()))
        {
            RebuildExplorer();
            return;
        }

        foreach (var e in Pages)
        {
            if (e.Kind == ExplorerKind.Blueprint && a.Model.Blueprint is { } bp)
            {
                var bpd = a.For("factory.yaml").Where(d => DiagnosticMatch.InScope(d, bp.Root)).ToList();
                e.ErrorCount = bpd.Count(d => d.Severity == Severity.Error);
                e.WarningCount = bpd.Count(d => d.Severity == Severity.Warning);
            }
        }

        foreach (var (header, items) in _sections)
        {
            foreach (var e in items.Where(i => i.File is not null))
            {
                var diags = a.For(e.File!.Path).ToList();
                e.ErrorCount = diags.Count(d => d.Severity == Severity.Error);
                e.WarningCount = diags.Count(d => d.Severity == Severity.Warning);
            }

            header.ErrorCount = items.Sum(i => i.ErrorCount);
            header.WarningCount = items.Sum(i => i.WarningCount);
        }
    }

    /// <summary>The name a borrowed file goes by: its folder for a part kept in a folder, else its file name.</summary>
    private static string BorrowedLabel(string sourcePath)
    {
        var parts = sourcePath.Split('/');
        var file = parts[^1];
        var isEntry = parts.Length >= 3 && (file.Equals("SKILL.md", StringComparison.OrdinalIgnoreCase)
            || file is "worker.md" or "scorer.md" or "automation.md" or "runner.yaml" or "suite.yaml");
        return isEntry ? parts[^2] : Path.GetFileNameWithoutExtension(file);
    }
}
