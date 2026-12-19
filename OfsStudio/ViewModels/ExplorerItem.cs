using Ofs.Core.Workspace;

namespace OfsStudio.ViewModels;

public enum ExplorerKind
{
    Overview,
    Blueprint,
    Changes,
    Header,
    File,
}

[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class ExplorerItem : ObservableObject
{
    public ExplorerItem(string id, ExplorerKind kind, string label, string glyph, int indent = 0, FactoryFile? file = null, string? detail = null)
    {
        Id = id;
        Kind = kind;
        Label = label;
        Glyph = glyph;
        Indent = indent;
        File = file;
        Detail = detail;
    }

    public string Id { get; }

    public ExplorerKind Kind { get; }

    public string Label { get; }

    public string Glyph { get; }

    public int Indent { get; }

    public FactoryFile? File { get; }

    public string? Detail { get; }

    public bool HasDetail => !string.IsNullOrEmpty(Detail);

    public bool IsHeader => Kind == ExplorerKind.Header;

    public bool IsEntry => Kind != ExplorerKind.Header;

    public Thickness IndentMargin => new(Indent * 16, 0, 0, 0);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasErrors))]
    private int _errorCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWarningsOnly))]
    private int _warningCount;

    [ObservableProperty]
    private bool _isDirty;

    [ObservableProperty]
    private bool _isSelected;

    public bool HasErrors => ErrorCount > 0;

    public bool HasWarningsOnly => ErrorCount == 0 && WarningCount > 0;

    public string ErrorText => ErrorCount.ToString();

    partial void OnErrorCountChanged(int value)
    {
        OnPropertyChanged(nameof(ErrorText));
        OnPropertyChanged(nameof(HasWarningsOnly));
    }
}
