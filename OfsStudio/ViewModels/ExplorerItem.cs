using Microsoft.UI.Xaml.Media;
using Ofs.Core.Workspace;

namespace OfsStudio.ViewModels;

public enum ExplorerKind
{
    Overview,
    Blueprint,
    Changes,

    /// <summary>A section of the factory's contents (Workers, Automations…), which opens and closes.</summary>
    Header,

    /// <summary>A small label inside a section that mixes kinds ("Webhooks" in More).</summary>
    Caption,

    File,

    /// <summary>A matching line of a factory file shown below a text-search result group.</summary>
    TextMatch,

    /// <summary>Shown after the first 100 text-search result lines.</summary>
    SearchLimit,

    /// <summary>Shown when the filter matches nothing.</summary>
    Empty,
}

/// <summary>A line of the left menu: one of the factory's pages, a section, or a file.</summary>
[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class ExplorerItem : ObservableObject
{
    public ExplorerItem(string id, ExplorerKind kind, string label, string glyph, int indent = 0, FactoryFile? file = null, string? detail = null, int line = 0)
    {
        Id = id;
        Kind = kind;
        Label = label;
        Glyph = glyph;
        Indent = indent;
        File = file;
        Detail = detail;
        Line = line;
    }

    public string Id { get; }

    public ExplorerKind Kind { get; }

    public string Label { get; }

    public string Glyph { get; }

    public int Indent { get; }

    public FactoryFile? File { get; }

    /// <summary>The 1-based location opened when this is a text search result.</summary>
    public int Line { get; }

    /// <summary>On a section: how many items it holds. On a page: a count to show (the number of changes).</summary>
    public string? Detail { get; }

    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    /// <summary>A worker's color, as on the blueprint.</summary>
    public Brush? Dot { get; init; }

    public bool HasDot => Dot is not null;

    /// <summary>Files without a dot keep a small icon, so names line up.</summary>
    public bool HasGlyph => Dot is null && !string.IsNullOrEmpty(Glyph);

    public string? Tooltip { get; init; }

    /// <summary>The section this line belongs to (for files and captions), or that it opens (for headers).</summary>
    public string? Section { get; init; }

    public bool IsPage => Kind is ExplorerKind.Overview or ExplorerKind.Blueprint or ExplorerKind.Changes;

    public bool IsHeader => Kind == ExplorerKind.Header;

    public bool IsCaption => Kind == ExplorerKind.Caption;

    public bool IsEmpty => Kind == ExplorerKind.Empty;

    public bool IsEntry => Kind == ExplorerKind.File;

    public bool IsTextMatch => Kind == ExplorerKind.TextMatch;

    public bool IsSearchLimit => Kind == ExplorerKind.SearchLimit;

    public Thickness IndentMargin => new(Indent * 16, 0, 0, 0);

    public Thickness CaptionMargin => new(38 + Indent * 16, 10, 12, 2);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChevronGlyph), nameof(ShowsErrors), nameof(ShowsWarnings), nameof(ExpandedText))]
    private bool _isExpanded;

    /// <summary>Right when closed, down when open.</summary>
    public string ChevronGlyph => IsExpanded ? "\uE70D" : "\uE76C";

    public string ExpandedText => IsExpanded ? "expanded" : "collapsed";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrors), nameof(ShowsErrors), nameof(ShowsWarnings))]
    private int _errorCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarningsOnly), nameof(ShowsWarnings))]
    private int _warningCount;

    [ObservableProperty]
    private bool _isDirty;

    [ObservableProperty]
    private bool _isSelected;

    public bool HasErrors => ErrorCount > 0;

    public bool HasWarningsOnly => ErrorCount == 0 && WarningCount > 0;

    /// <summary>A section shows its files' problems only while closed; open, each file shows its own.</summary>
    public bool ShowsErrors => HasErrors && !(IsHeader && IsExpanded);

    public bool ShowsWarnings => HasWarningsOnly && !(IsHeader && IsExpanded);

    public string ErrorText => ErrorCount.ToString();

    partial void OnErrorCountChanged(int value)
    {
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasWarningsOnly));
    }
}
