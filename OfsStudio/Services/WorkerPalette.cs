using Microsoft.UI.Xaml.Media;
using Ofs.Core.Model;

namespace OfsStudio.Services;

/// <summary>Stable colors per worker, taken from the WorkerColor0..7 resources in Styles/Studio.xaml.</summary>
public sealed class WorkerPalette
{
    private const int Count = 8;
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);
    private readonly HashSet<string> _atNames = new(StringComparer.Ordinal);

    public void Reset(FactoryModel model)
    {
        _index.Clear();
        _atNames.Clear();
        foreach (var w in model.Workers.Keys.Where(k => k.StartsWith('@'))) _atNames.Add(w);
        if (model.Foreman is { } f) _index[f.Name] = 0;
        foreach (var w in model.Workers.Keys) Assign(w);
        if (model.Blueprint is { } bp)
        {
            foreach (var s in bp.AllStages()) if (s.Worker is { } sw) Assign(sw);
        }
    }

    private int Assign(string worker)
    {
        // "uno/verifier" in the blueprint and the borrowed worker "@uno/verifier" are the same worker.
        if (!worker.StartsWith('@') && _atNames.Contains("@" + worker)) worker = "@" + worker;
        if (!_index.TryGetValue(worker, out var i))
        {
            i = _index.Count % Count;
            _index[worker] = i;
        }

        return i;
    }

    public Brush BrushFor(string? worker) => Resource(worker is null ? "OutlineBrush" : $"WorkerBrush{Assign(worker)}");

    public Brush TintFor(string? worker) => Resource(worker is null ? "SurfaceVariantBrush" : $"WorkerTintBrush{Assign(worker)}");

    public static Brush Resource(string key) =>
        Application.Current.Resources.TryGetValue(key, out var v) && v is Brush b ? b : new SolidColorBrush(Microsoft.UI.Colors.Gray);
}
