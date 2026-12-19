using Ofs.Core;
using OfsStudio.Services;

namespace OfsStudio.ViewModels;

/// <summary>What child view models need from the shell.</summary>
public interface IStudioHost
{
    AnalysisResult? Analysis { get; }

    WorkerPalette Palette { get; }

    /// <summary>Applies an edit to factory.yaml text and re-analyzes. Returns false (and reports) on failure.</summary>
    bool EditFactory(Func<string, string> edit, string description);

    void OpenFile(string path, int line = 0);

    void ShowBlueprint();

    /// <summary>Undoes the last structured edit of factory.yaml.</summary>
    IRelayCommand UndoCommand { get; }

    /// <summary>Runs a move between places so Back can return to where the user was.</summary>
    void Navigate(Action move);

    void ShowMessage(string message, bool isError = false);

    /// <summary>The parts the factory borrows are being read from GitHub.</summary>
    bool IsSharedLoading { get; }

    /// <summary>Reads the borrowed parts again after a failure.</summary>
    IRelayCommand ReloadSharedCommand { get; }
}
