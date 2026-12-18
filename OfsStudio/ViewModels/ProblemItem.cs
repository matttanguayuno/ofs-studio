using Ofs.Core;

namespace OfsStudio.ViewModels;

[Microsoft.UI.Xaml.Data.Bindable]
public sealed class ProblemItem
{
    public ProblemItem(Diagnostic diagnostic) => Diagnostic = diagnostic;

    public Diagnostic Diagnostic { get; }

    public string Message => Diagnostic.Message;

    public string Location => Diagnostic.Location;

    public string Source => Diagnostic.Source;

    public bool IsError => Diagnostic.Severity == Severity.Error;

    public bool IsWarning => Diagnostic.Severity == Severity.Warning;

    public bool IsInfo => Diagnostic.Severity == Severity.Info;

    public string Glyph => Diagnostic.Severity switch
    {
        Severity.Error => Glyphs.Error,
        Severity.Warning => Glyphs.Warning,
        _ => Glyphs.Info,
    };
}
