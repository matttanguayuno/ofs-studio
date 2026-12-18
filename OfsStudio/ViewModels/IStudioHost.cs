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

    void ShowMessage(string message, bool isError = false);
}
