using System.Collections.ObjectModel;
using Ofs.Core.Compare;

namespace OfsStudio.ViewModels;

/// <summary>The "Propose change" dialog: sends the edits made here to GitHub as a pull request.</summary>
[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class ProposeChangeViewModel : ObservableObject
{
    public const string NewTokenUrl = "https://github.com/settings/personal-access-tokens/new";

    /// <summary>Where the pull request goes, in words: "acme/factory, into main".</summary>
    public string Where { get; init; } = "";

    /// <summary>The pull request the factory was opened from, if the edits can be added to it.</summary>
    public int? FromPull { get; init; }

    public bool CanAddToPull => FromPull is not null;

    public string AddToPullLabel => FromPull is { } n ? $"Add them to pull request #{n}" : "";

    public string NewPullLabel => FromPull is { } n ? $"Open a new pull request for them, into pull request #{n}'s branch" : "";

    public ObservableCollection<ChangeRow> Changes { get; } = [];

    /// <summary>"…and 12 more", when the list is cut short.</summary>
    public string MoreChanges { get; private set; } = "";

    public bool HasMoreChanges => MoreChanges.Length > 0;

    public string FilesText { get; private set; } = "";

    [ObservableProperty]
    private string _title = "";

    [ObservableProperty]
    private string _description = "";

    [ObservableProperty]
    private string _token = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNewPull))]
    private bool _addToPull;

    public bool IsNewPull
    {
        get => !AddToPull;
        set => AddToPull = !value;
    }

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

    /// <summary>Set once the pull request is open: the dialog then shows where it is.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing))]
    private bool _isDone;

    public bool IsEditing => !IsDone;

    [ObservableProperty]
    private string _doneText = "";

    [ObservableProperty]
    private string _doneDetail = "";

    [ObservableProperty]
    private Uri? _pullUrl;

    [ObservableProperty]
    private string _pullLinkText = "";

    public void SetChanges(IReadOnlyList<ChangeItem> items, IReadOnlyList<string> files)
    {
        const int Shown = 5;
        Changes.Clear();
        foreach (var item in items.Take(Shown)) Changes.Add(ChangeRow.For(item));
        MoreChanges = items.Count > Shown ? $"…and {items.Count - Shown} more" : "";
        FilesText = files.Count == 1 ? $"1 file: {files[0]}" : $"{files.Count} files: {string.Join(", ", files)}";
    }
}
