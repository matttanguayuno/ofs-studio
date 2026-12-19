using Ofs.Core.GitHub;
using Ofs.Core.Workspace;
using Ofs.Core.Yaml;

namespace Ofs.Core.Sharing;

/// <summary>
/// The shared sources a factory's import files point to, loaded once and kept on the workspace so every analysis
/// can draw the borrowed parts. Loading is the host's job (it needs the network); the analyzer only reads this.
/// </summary>
public sealed class SharedParts
{
    private readonly Dictionary<string, FactoryFile> _files = new(StringComparer.Ordinal);

    public SharedParts(string signature, IReadOnlyDictionary<string, SharedSource> sources, IReadOnlyDictionary<string, string> problems,
        IReadOnlyDictionary<string, string> keys)
    {
        Signature = signature;
        Sources = sources;
        Problems = problems;
        Keys = keys;
        foreach (var (alias, source) in sources)
        {
            foreach (var (path, text) in source.Files)
            {
                var file = FactoryFile.Borrowed(alias, path, text);
                _files[file.Path] = file;
            }
        }
    }

    /// <summary>The import files this was loaded for; when it no longer matches, load again.</summary>
    public string Signature { get; }

    /// <summary>The loaded sources, by import alias.</summary>
    public IReadOnlyDictionary<string, SharedSource> Sources { get; }

    /// <summary>Why a source could not be loaded, by import alias, in plain words.</summary>
    public IReadOnlyDictionary<string, string> Problems { get; }

    /// <summary>The <see cref="ImportSpec.CacheKey"/> each alias was loaded for.</summary>
    public IReadOnlyDictionary<string, string> Keys { get; }

    /// <summary>A borrowed file by its <c>@alias/path</c>.</summary>
    public FactoryFile? Get(string path) => _files.GetValueOrDefault(path.Replace('\\', '/').TrimStart('/'));

    /// <summary>A borrowed file by alias and path in the source.</summary>
    public FactoryFile? File(string alias, string sourcePath) => _files.GetValueOrDefault($"@{alias}/{sourcePath}");

    /// <summary>The import files' paths and text: what decides whether the shared parts must be loaded again.</summary>
    public static string SignatureOf(FactoryWorkspace ws) =>
        string.Join("\n\u0000", ws.OfKind(FileKind.Import).OrderBy(f => f.Path, StringComparer.Ordinal).Select(f => f.Path + "\n" + f.Text));

    /// <summary>The import files of a workspace that name a source, by alias.</summary>
    public static IReadOnlyList<ImportSpec> ReadImports(FactoryWorkspace ws)
    {
        var specs = new List<ImportSpec>();
        foreach (var f in ws.OfKind(FileKind.Import).OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            if (f.Name is null or "warp" or "team" || specs.Any(s => s.Alias == f.Name)) continue;
            var yaml = ParsedYaml.Parse(f.Text, f.Path);
            if (yaml.Error is null && ImportSpec.Parse(f.Name, yaml.Root, out _) is { } spec) specs.Add(spec);
        }

        return specs;
    }

    /// <summary>True when the workspace borrows parts that OFS Studio could load.</summary>
    public static bool HasImports(FactoryWorkspace ws) => ReadImports(ws).Count > 0;

    /// <summary>
    /// Loads every source the workspace's import files name, at the same time. A source that cannot be read is
    /// recorded in <see cref="Problems"/>; the others still load.
    /// </summary>
    public static async Task<SharedParts> LoadAsync(FactoryWorkspace ws, Func<ImportSpec, CancellationToken, Task<SharedSource>> load,
        CancellationToken ct = default)
    {
        var signature = SignatureOf(ws);
        var specs = ReadImports(ws);
        var sources = new Dictionary<string, SharedSource>(StringComparer.Ordinal);
        var problems = new Dictionary<string, string>(StringComparer.Ordinal);
        var keys = specs.ToDictionary(s => s.Alias, s => s.CacheKey, StringComparer.Ordinal);

        async Task One(ImportSpec spec)
        {
            if (!spec.IsGitHub)
            {
                lock (problems) problems[spec.Alias] = $"OFS Studio can only read parts from GitHub, and {spec.Slug} is on {spec.Host}.";
                return;
            }

            try
            {
                var source = await load(spec, ct);
                lock (sources) sources[spec.Alias] = source;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (GitHubException ex)
            {
                lock (problems) problems[spec.Alias] = ex.Message;
            }
            catch (HttpRequestException)
            {
                lock (problems) problems[spec.Alias] = "GitHub could not be reached. Check the connection and open the factory again.";
            }
            catch (Exception ex)
            {
                lock (problems) problems[spec.Alias] = ex.Message;
            }
        }

        await Task.WhenAll(specs.Select(One));
        return new SharedParts(signature, sources, problems, keys);
    }

    /// <summary>Reads sources from GitHub with <paramref name="client"/>.</summary>
    public static Func<ImportSpec, CancellationToken, Task<SharedSource>> FromGitHub(GitHubClient client) =>
        (spec, ct) => SharedSource.LoadAsync(client, spec.Owner, spec.Repo, spec.Ref, spec.Path, ct);
}
