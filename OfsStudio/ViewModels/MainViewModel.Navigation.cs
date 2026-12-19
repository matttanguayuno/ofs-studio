using Ofs.Core.Workspace;

namespace OfsStudio.ViewModels;

/// <summary>The browser's history, which the app's places are written into. Null outside a browser.</summary>
public interface IBrowserHistory
{
    /// <summary>Adds an entry after the current one (dropping those after it), for the place with this id.</summary>
    void Push(int place);

    /// <summary>Makes the current entry stand for the place with this id.</summary>
    void Replace(int place);

    /// <summary>Moves back (negative) or forward (positive) through the entries, as the browser's buttons do.</summary>
    void Go(int delta);
}

/// <summary>
/// Back and forward. Every move between pages, files and diagram levels is remembered as a place. In a browser, each
/// place is also an entry of the browser's history, so its Back and Forward buttons (and Alt+arrows, and the
/// mouse's side buttons) move through them like on any website. On the desktop, Alt+Left/Right and the mouse's
/// side buttons do the same.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>The places visited, in the same order as the browser's entries for them.</summary>
    private readonly List<Step> _entries = [];
    private int _index = -1;
    private int _nextId;
    private int _navigationDepth;
    private bool _restoring;

    /// <summary>Set in a browser: places are then written into the browser's history.</summary>
    public IBrowserHistory? Browser { get; set; }

    /// <summary>
    /// Runs a move and remembers where it leads. Nested moves (a command that opens a factory and then shows its
    /// diagram) are remembered once, as a single step.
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

    /// <summary>
    /// Makes the browser's current entry stand for where the app is now. Called once in a browser, as the app starts,
    /// so that an entry left over from before a reload is never mistaken for the current one.
    /// </summary>
    public void StartHistory()
    {
        if (Browser is null || _index >= 0) return;
        _entries.Add(new Step(_nextId++, Here()));
        _index = 0;
        Browser.Replace(_entries[0].Id);
    }

    [RelayCommand]
    private Task GoBack() => StepAsync(-1);

    [RelayCommand]
    private Task GoForward() => StepAsync(1);

    private async Task StepAsync(int direction)
    {
        // In a browser, the browser moves first and then says where it went (OnBrowserMoved).
        if (Browser is not null)
        {
            Browser.Go(direction);
            return;
        }

        if (NextPlace(_index, direction) is var target and >= 0) await MoveToAsync(target);
    }

    /// <summary>
    /// The browser went back or forward to the entry of the place with this id; -1 for an entry this page did not
    /// make (one from before the page was reloaded, whose place is gone).
    /// </summary>
    public async void OnBrowserMoved(int id)
    {
        if (Browser is null) return;
        var target = id < 0 ? -1 : _entries.FindIndex(e => e.Id == id);
        if (target < 0)
        {
            // Pass it by. Going back, that leads out of the app, as Back would; going forward, back to this place.
            Browser.Go(-1);
            return;
        }

        if (target == _index) return;
        if (_entries[target].Place is null)
        {
            // A place that was forgotten (its factory's edits were discarded): go on to the next one.
            var direction = Math.Sign(target - _index);
            var next = NextPlace(target, direction);
            Browser.Go(next >= 0 ? next - target : direction < 0 ? -(target + 1) : _index - target);
            return;
        }

        var from = _index;
        if (!await MoveToAsync(target)) Browser.Go(from - target);
    }

    /// <summary>Shows a remembered place. False when the user chose to keep unsaved changes instead.</summary>
    private async Task<bool> MoveToAsync(int target)
    {
        var place = _entries[target].Place!;
        var leaving = Workspace;
        if (place.Workspace != leaving)
        {
            if (!await ConfirmLeaveAsync()) return false;
            if (leaving is not null && leaving.Files.Any(f => f.IsDirty)) Forget(leaving);
        }

        _index = target;
        _restoring = true;
        try
        {
            Restore(place);
        }
        finally
        {
            _restoring = false;
        }

        DropRepeats();
        return true;
    }

    private void ClearHistory()
    {
        _entries.Clear();
        _index = -1;
    }

    private Place Here() => new(
        Workspace,
        SourceText,
        View,
        View == StudioView.Document ? Document.File?.Path : null,
        View == StudioView.Blueprint ? Blueprint.ScopePath : null);

    private void Remember(Place before)
    {
        if (_index < 0)
        {
            _entries.Add(new Step(_nextId++, before));
            _index = 0;
            Browser?.Replace(_entries[0].Id);
        }
        else
        {
            // Keep the current entry true to where the user was: not every change of view is made through Navigate.
            _entries[_index].Place = before;
        }

        var now = Here();
        if (before.IsSameAs(now)) return;

        // Leaving a factory whose edits the user chose to discard: going back to it would bring them back.
        if (before.Workspace is { } left && left != now.Workspace && left.Files.Any(f => f.IsDirty)) Forget(left);

        _entries.RemoveRange(_index + 1, _entries.Count - _index - 1);
        _entries.Add(new Step(_nextId++, now));
        _index = _entries.Count - 1;
        Browser?.Push(_entries[_index].Id);
        DropRepeats();
    }

    /// <summary>The next place still remembered, from an entry in a direction; -1 if there is none.</summary>
    private int NextPlace(int from, int direction)
    {
        for (var i = from + direction; i >= 0 && i < _entries.Count; i += direction)
        {
            if (_entries[i].Place is not null) return i;
        }

        return -1;
    }

    /// <summary>Forgets every place in a factory. Their browser entries stay, and are passed by.</summary>
    private void Forget(FactoryWorkspace workspace)
    {
        foreach (var e in _entries.Where(e => e.Place?.Workspace == workspace)) e.Place = null;
    }

    /// <summary>Forgets a place that repeats the one before it (Home, then Home), so one step never seems to do nothing.</summary>
    private void DropRepeats()
    {
        Step? previous = null;
        for (var i = 0; i < _entries.Count; i++)
        {
            var e = _entries[i];
            if (e.Place is null) continue;
            if (previous?.Place is { } p && p.IsSameAs(e.Place))
            {
                if (i != _index)
                {
                    e.Place = null;
                    continue;
                }

                previous.Place = null;
            }

            previous = e;
        }
    }

    private void Restore(Place place)
    {
        if (place.Workspace is null)
        {
            ClearWorkspace();
            if (place.View is StudioView.Learn or StudioView.Parts) View = place.View;
            if (place.View == StudioView.Parts) EnsurePartsLoading();
            return;
        }

        if (place.Workspace != Workspace) Load(place.Workspace, place.Source);
        switch (place.View)
        {
            case StudioView.Learn:
                View = StudioView.Learn;
                break;
            case StudioView.Parts:
                View = StudioView.Parts;
                EnsurePartsLoading();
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

    /// <summary>One remembered step: a browser history entry and its place (null once forgotten).</summary>
    private sealed class Step(int id, Place place)
    {
        public int Id { get; } = id;

        public Place? Place { get; set; } = place;
    }

    /// <summary>A place the user can go back or forward to.</summary>
    private sealed record Place(FactoryWorkspace? Workspace, string Source, StudioView View, string? FilePath, object[]? ScopePath)
    {
        public bool IsSameAs(Place other) =>
            Workspace == other.Workspace
            && View == other.View
            && FilePath == other.FilePath
            && (ScopePath ?? []).SequenceEqual(other.ScopePath ?? []);
    }
}
