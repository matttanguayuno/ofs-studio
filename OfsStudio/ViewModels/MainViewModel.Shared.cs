using Ofs.Core.GitHub;
using Ofs.Core.Sharing;
using Ofs.Core.Workspace;

namespace OfsStudio.ViewModels;

/// <summary>
/// Borrowed parts: when a factory's import files point to shared sources on GitHub, read them so the blueprint, the
/// map and the files show the borrowed parts for real.
/// </summary>
public sealed partial class MainViewModel
{
    /// <summary>Sources read this session, by what was read, so reopening a factory or editing an import costs nothing.</summary>
    private static readonly Dictionary<string, Task<SharedSource>> s_sources = new(StringComparer.Ordinal);

    private (FactoryWorkspace Workspace, string Signature)? _sharedLoad;

    [ObservableProperty]
    private bool _isSharedLoading;

    /// <summary>Reads the shared sources when the workspace's import files changed since they were last read.</summary>
    private void EnsureSharedParts(FactoryWorkspace ws)
    {
        var signature = SharedParts.SignatureOf(ws);
        if (ws.Shared?.Signature == signature || _sharedLoad == (ws, signature)) return;
        if (!SharedParts.HasImports(ws))
        {
            ws.Shared = null;
            return;
        }

        _sharedLoad = (ws, signature);
        _ = LoadSharedAsync(ws, signature);
    }

    private async Task LoadSharedAsync(FactoryWorkspace ws, string signature)
    {
        IsSharedLoading = true;
        try
        {
            var client = new GitHubClient(s_http, _lastToken.Length > 0 ? _lastToken : null);
            var parts = await SharedParts.LoadAsync(ws, (spec, ct) => ReadSource(client, spec, ct));
            if (parts.Signature != signature || _sharedLoad != (ws, signature)) return;
            ws.Shared = parts;
        }
        catch (Exception ex)
        {
            // Keep the failure, so the next analysis explains it instead of reading again and again.
            var specs = SharedParts.ReadImports(ws);
            if (_sharedLoad == (ws, signature))
            {
                ws.Shared = new SharedParts(signature, new Dictionary<string, SharedSource>(),
                    specs.ToDictionary(s => s.Alias, _ => ex.Message), specs.ToDictionary(s => s.Alias, s => s.CacheKey));
            }
        }
        finally
        {
            if (_sharedLoad == (ws, signature))
            {
                _sharedLoad = null;
                IsSharedLoading = false;
            }
        }

        if (Workspace == ws) Reanalyze();
    }

    /// <summary>Reads the borrowed parts of another version of the factory (the side a comparison starts from).</summary>
    private Task<SharedParts> LoadSharedFor(FactoryWorkspace ws)
    {
        var client = new GitHubClient(s_http, _lastToken.Length > 0 ? _lastToken : null);
        return SharedParts.LoadAsync(ws, (spec, ct) => ReadSource(client, spec, ct));
    }

    private static Task<SharedSource> ReadSource(GitHubClient client, ImportSpec spec, CancellationToken ct)
    {
        lock (s_sources)
        {
            if (s_sources.TryGetValue(spec.CacheKey, out var task) && !task.IsFaulted && !task.IsCanceled) return task;
            return s_sources[spec.CacheKey] = Read();
        }

        async Task<SharedSource> Read()
        {
            try
            {
                return await SharedSource.LoadAsync(client, spec.Owner, spec.Repo, spec.Ref, spec.Path, ct);
            }
            catch (GitHubException ex) when (ex.IsRateLimited)
            {
                throw new GitHubException("GitHub limits how much each visitor can read in an hour, and that limit was reached. "
                    + (ex.ResetsAt is { } at ? $"Try again after {at}." : "Try again later."));
            }
        }
    }

    /// <summary>Reads the borrowed parts again, after a failure.</summary>
    [RelayCommand]
    private void ReloadShared()
    {
        if (Workspace is not { } ws) return;
        lock (s_sources)
        {
            foreach (var key in s_sources.Where(kv => kv.Value.IsCompleted && !kv.Value.IsCompletedSuccessfully).Select(kv => kv.Key).ToList()) s_sources.Remove(key);
        }

        if (ws.Shared is { Problems.Count: > 0 }) ws.Shared = null;
        Reanalyze();
    }
}
