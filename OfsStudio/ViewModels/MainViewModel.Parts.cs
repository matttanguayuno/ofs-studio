using Ofs.Core.GitHub;
using Ofs.Core.Parts;

namespace OfsStudio.ViewModels;

/// <summary>The parts library: Uno Platform's ready-made factory parts, read from GitHub.</summary>
public sealed partial class MainViewModel
{
    private Task? _partsLoad;

    /// <summary>The library, once read. Null while it loads or when it could not be read.</summary>
    [ObservableProperty]
    private PartsLibrary? _parts;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPartsError))]
    private string? _partsError;

    [ObservableProperty]
    private bool _isPartsLoading;

    public bool HasPartsError => PartsError is not null;

    public bool IsParts => View == StudioView.Parts;

    public string PartsSourceUrl => $"https://github.com/{PartsLibrary.UnoOwner}/{PartsLibrary.UnoRepo}";

    public string PartsSourceLabel => $"{PartsLibrary.UnoOwner}/{PartsLibrary.UnoRepo}";

    [RelayCommand]
    private void ShowParts()
    {
        Navigate(() => View = StudioView.Parts);
        EnsurePartsLoading();
    }

    /// <summary>Reads the library the first time the page shows, and again after a failure.</summary>
    private void EnsurePartsLoading()
    {
        if (Parts is null && _partsLoad is not { IsCompleted: false }) _partsLoad = LoadPartsAsync();
    }

    [RelayCommand]
    private Task ReloadParts()
    {
        if (_partsLoad is { IsCompleted: false }) return _partsLoad;
        return _partsLoad = LoadPartsAsync();
    }

    private async Task LoadPartsAsync()
    {
        IsPartsLoading = true;
        PartsError = null;
        try
        {
            // A token typed in "Open from GitHub" this session raises GitHub's hourly limit here too.
            Parts = await PartsLibrary.LoadAsync(new GitHubClient(s_http, _lastToken.Length > 0 ? _lastToken : null));
        }
        catch (GitHubException ex) when (ex.IsRateLimited)
        {
            PartsError = "GitHub limits how much each visitor can read in an hour, and that limit was reached. "
                + (ex.ResetsAt is { } at ? $"Try again after {at}." : "Try again later.");
        }
        catch (GitHubException ex)
        {
            PartsError = ex.Message;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            PartsError = "Could not reach GitHub. Check your connection, then try again.";
        }
        catch (Exception ex)
        {
            PartsError = $"Could not read the parts library: {ex.Message}";
        }
        finally
        {
            IsPartsLoading = false;
        }
    }

    /// <summary>Opens a pack as a factory of its own, with every part copied in.</summary>
    [RelayCommand]
    private async Task OpenPack(string? name)
    {
        if (Parts is not { } library || name is null || !await ConfirmLeaveAsync()) return;
        var pack = library.Packs.First(p => p.Name == name);
        Navigate(() => Load(library.OpenPack(name), $"Parts library · {pack.Title}"));
        ShowMessage($"Opened the '{pack.Title}' pack with every part copied in. Change anything, then use Save to keep it in a folder.");
    }
}
