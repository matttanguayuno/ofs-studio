using Ofs.Core.Workspace;

namespace OfsStudio.ViewModels;

/// <summary>Back navigation: every user move between pages, files and diagram levels is remembered.</summary>
public sealed partial class MainViewModel
{
    private const int MaxHistory = 100;

    private readonly List<Place> _history = [];
    private int _navigationDepth;
    private bool _restoring;

    [ObservableProperty]
    private bool _canGoBack;

    /// <summary>
    /// Runs a move and remembers where the user was before it. Nested moves (a command that opens a factory and
    /// then shows its diagram) are remembered once, as a single step.
    /// </summary>
    public void Navigate(Action move)
    {
        var before = _navigationDepth == 0 && !_restoring ? Here() : null;
        _navigationDepth++;
        try
        {
            move();
        }
        finally
        {
            _navigationDepth--;
        }

        if (before is not null) Remember(before);
    }

    [RelayCommand]
    private async Task GoBack()
    {
        if (_history.Count == 0) return;
        var leaving = Workspace;
        if (_history[^1].Workspace != leaving)
        {
            if (!await ConfirmLeaveAsync()) return;
            if (leaving is not null && leaving.Files.Any(f => f.IsDirty)) Forget(leaving);
        }

        var target = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        _restoring = true;
        try
        {
            Restore(target);
        }
        finally
        {
            _restoring = false;
            CanGoBack = _history.Count > 0;
        }
    }

    private void ClearHistory()
    {
        _history.Clear();
        CanGoBack = false;
    }

    private Place Here() => new(
        Workspace,
        SourceText,
        View,
        View == StudioView.Document ? Document.File?.Path : null,
        View == StudioView.Blueprint ? Blueprint.ScopePath : null);

    private void Remember(Place before)
    {
        var now = Here();
        if (before.IsSameAs(now)) return;

        // Leaving a factory whose edits the user chose to discard: going back to it would bring them back.
        if (before.Workspace is { } left && left != now.Workspace && left.Files.Any(f => f.IsDirty))
        {
            Forget(left);
            return;
        }

        _history.Add(before);
        if (_history.Count > MaxHistory) _history.RemoveAt(0);
        CanGoBack = true;
    }

    private void Forget(FactoryWorkspace workspace)
    {
        _history.RemoveAll(p => p.Workspace == workspace);

        // Drop the doubled entries left behind (Home, Home) so one Back never does nothing.
        for (var i = _history.Count - 1; i > 0; i--)
        {
            if (_history[i].IsSameAs(_history[i - 1])) _history.RemoveAt(i);
        }

        var here = Here();
        while (_history.Count > 0 && _history[^1].IsSameAs(here)) _history.RemoveAt(_history.Count - 1);

        CanGoBack = _history.Count > 0;
    }

    private void Restore(Place place)
    {
        if (place.Workspace is null)
        {
            ClearWorkspace();
            if (place.View == StudioView.Learn) View = StudioView.Learn;
            return;
        }

        if (place.Workspace != Workspace) Load(place.Workspace, place.Source);
        switch (place.View)
        {
            case StudioView.Learn:
                View = StudioView.Learn;
                break;
            case StudioView.Blueprint:
                Blueprint.ShowScope(place.ScopePath);
                ShowBlueprint();
                break;
            case StudioView.Document when place.FilePath is { } path && Workspace?.Get(path) is not null:
                OpenFile(path);
                break;
            case StudioView.Changes when Changes.IsActive:
                ShowChanges();
                break;
            default:
                ShowOverview();
                break;
        }
    }

    /// <summary>A place the user can go back to.</summary>
    private sealed record Place(FactoryWorkspace? Workspace, string Source, StudioView View, string? FilePath, object[]? ScopePath)
    {
        public bool IsSameAs(Place other) =>
            Workspace == other.Workspace
            && View == other.View
            && FilePath == other.FilePath
            && (ScopePath ?? []).SequenceEqual(other.ScopePath ?? []);
    }
}
