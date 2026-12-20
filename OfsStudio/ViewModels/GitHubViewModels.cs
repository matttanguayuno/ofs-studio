using System.Collections.ObjectModel;
using Ofs.Core.GitHub;

namespace OfsStudio.ViewModels;

/// <summary>Where a factory opened from GitHub came from.</summary>
public sealed record GitHubOrigin(GitHubSource Source, string Ref, string Commit, string Root, GitHubPull? Pull = null)
{
    /// <summary>What the header shows as the branch: the branch name, or the pull request.</summary>
    public string RefLabel => Pull is { } p ? $"PR #{p.Number}" : Ref.Length == 40 ? Ref[..7] : Ref;

    public string Location => $"{Source.Slug}{(Root.Length == 0 ? "" : "/" + Root)}";

    public string WebUrl => Pull?.HtmlUrl is { Length: > 0 } url ? url : Source.WebUrl(Ref, Root);
}

/// <summary>A factory folder to choose when a repository holds several.</summary>
[Microsoft.UI.Xaml.Data.Bindable]
public sealed class FactoryChoice(string root, string slug, string? changedNote = null)
{
    public string Root { get; } = root;

    public string Label { get; } = root.Length == 0 ? slug : root[(root.LastIndexOf('/') + 1)..];

    public string Detail { get; } = root.Length == 0 ? "at the top of the repository" : root;

    /// <summary>Set when the branch or pull request changes this factory.</summary>
    public string? ChangedNote { get; } = changedNote;

    public bool IsChanged => changedNote is not null;
}

/// <summary>The "Open from GitHub" dialog: a link and an optional token, then (for some repositories) which factory.</summary>
[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class GitHubOpenViewModel : ObservableObject
{
    [ObservableProperty]
    private string _link = "";

    /// <summary>The dialog starts opening the link as soon as it shows (for a link given in the web address).</summary>
    public bool OpenAtOnce { get; set; }

    /// <summary>The folder of the factory to open when the repository holds several, or null to ask.</summary>
    public string? WantedFactory { get; set; }

    [ObservableProperty]
    private string _token = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    private string? _error;

    public bool HasError => !string.IsNullOrEmpty(Error);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isBusy;

    public bool IsIdle => !IsBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgress))]
    private string? _progress;

    public bool HasProgress => !string.IsNullOrEmpty(Progress);

    /// <summary>Second step: the repository holds several factories.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEnteringLink))]
    private bool _isPickingFactory;

    public bool IsEnteringLink => !IsPickingFactory;

    [ObservableProperty]
    private string _pickTitle = "";

    public ObservableCollection<FactoryChoice> Factories { get; } = [];

    [ObservableProperty]
    private FactoryChoice? _selectedFactory;

    /// <summary>Kept between the two steps.</summary>
    internal GitHubSource? Source { get; set; }

    internal GitHubTree? Tree { get; set; }

    internal string Ref { get; set; } = "";

    internal GitHubPull? Pull { get; set; }
}

[Microsoft.UI.Xaml.Data.Bindable]
public sealed class BranchItem(string name, string? note, bool isCurrent)
{
    public string Name { get; } = name;

    public string? Note { get; } = note;

    public bool HasNote => !string.IsNullOrEmpty(Note);

    public bool IsCurrent { get; } = isCurrent;
}

/// <summary>A filterable list of branches in a flyout: to switch to one, or to compare with one.</summary>
[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class BranchPicker(string title, string hint, Func<string, Task> pick) : ObservableObject
{
    private IReadOnlyList<GitHubBranch> _branches = [];
    private string? _current;
    private string? _default;
    private string? _currentNote;

    public string Title { get; } = title;

    public string Hint { get; } = hint;

    public ObservableCollection<BranchItem> Items { get; } = [];

    [ObservableProperty]
    private string _filter = "";

    [ObservableProperty]
    private string _emptyText = "";

    public bool IsEmpty => Items.Count == 0;

    /// <summary>Raised when a branch is chosen, so the page can close the flyout.</summary>
    public event Action? Picked;

    public void SetBranches(IReadOnlyList<GitHubBranch> branches, string? current, string? defaultBranch, string? currentNote)
    {
        _branches = branches;
        _current = current;
        _default = defaultBranch;
        _currentNote = currentNote;
        Filter = "";
        Rebuild();
    }

    partial void OnFilterChanged(string value) => Rebuild();

    private void Rebuild()
    {
        Items.Clear();
        var filter = Filter.Trim();
        foreach (var b in _branches)
        {
            if (filter.Length > 0 && !b.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)) continue;
            var notes = new List<string>();
            if (b.Name == _default) notes.Add("default");
            if (b.Name == _current && _currentNote is not null) notes.Add(_currentNote);
            Items.Add(new BranchItem(b.Name, notes.Count == 0 ? null : string.Join(" · ", notes), b.Name == _current));
            if (Items.Count >= 200) break;
        }

        EmptyText = _branches.Count == 0 ? "No branches." : $"No branch matches '{filter}'.";
        OnPropertyChanged(nameof(IsEmpty));
    }

    [RelayCommand]
    private async Task Pick(BranchItem? item)
    {
        if (item is null) return;
        Picked?.Invoke();
        await pick(item.Name);
    }
}
