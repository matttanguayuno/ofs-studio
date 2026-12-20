namespace Ofs.Core;

/// <summary>Formats the document Problems panel heading from its diagnostic count.</summary>
public static class ProblemHeading
{
    public static string ForCount(int count) => count == 0 ? "Problems" : $"Problems ({count})";
}
