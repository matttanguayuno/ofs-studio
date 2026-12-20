namespace Ofs.Core.Workspace;

/// <summary>An in-memory Factory tree. Loading and saving are left to the host (file system, browser, samples).</summary>
public sealed class FactoryWorkspace
{
    private readonly SortedDictionary<string, FactoryFile> _files = new(StringComparer.Ordinal);

    public FactoryWorkspace(string displayName, string? rootPath = null)
    {
        DisplayName = displayName;
        RootPath = rootPath;
    }

    /// <summary>Name shown for the tree (folder name or sample name).</summary>
    public string DisplayName { get; set; }

    /// <summary>Directory on disk the tree was loaded from, if any.</summary>
    public string? RootPath { get; set; }

    /// <summary>Host-specific handle for the tree's location (for example a storage folder).</summary>
    public object? Tag { get; set; }

    public IReadOnlyCollection<FactoryFile> Files => _files.Values;

    /// <summary>
    /// The shared sources the import files point to, once the host has loaded them. The analyzer draws borrowed
    /// parts from these; their files are never saved or compared with the factory's own.
    /// </summary>
    public Sharing.SharedParts? Shared { get; set; }

    /// <summary>A file of the factory, or a borrowed file (<c>@alias/path</c>) of a loaded shared source.</summary>
    public FactoryFile? Find(string path) => Get(path) ?? Shared?.Get(path);

    public FactoryFile? FactoryYaml => Get("factory.yaml");

    public bool IsDirty => _files.Values.Any(f => f.IsDirty);

    public FactoryFile? Get(string path) => _files.TryGetValue(Normalize(path), out var f) ? f : null;

    public bool Contains(string path) => _files.ContainsKey(Normalize(path));

    public FactoryFile Add(string path, string text, bool isNew = false)
    {
        var f = new FactoryFile(path, text, isNew);
        _files[f.Path] = f;
        return f;
    }

    public bool Remove(string path) => _files.Remove(Normalize(path));

    /// <summary>The factory as it was last loaded or saved: edits left out, new files too. Borrowed parts are shared.</summary>
    public FactoryWorkspace SavedCopy()
    {
        var copy = new FactoryWorkspace(DisplayName, RootPath) { Shared = Shared };
        foreach (var f in _files.Values)
        {
            if (f.SavedText is { } text) copy.Add(f.Path, text);
        }

        return copy;
    }

    public IEnumerable<FactoryFile> OfKind(FileKind kind) => _files.Values.Where(f => f.Kind == kind);

    private static string Normalize(string path) => path.Replace('\\', '/').TrimStart('/');

    /// <summary>Loads a Factory tree from a directory. Binary and very large files are skipped.</summary>
    public static FactoryWorkspace LoadDirectory(string root, int maxFileBytes = 1_000_000)
    {
        var ws = new FactoryWorkspace(new DirectoryInfo(root).Name, root);
        foreach (var file in EnumerateFiles(new DirectoryInfo(root)))
        {
            if (file.Length > maxFileBytes) continue;
            var bytes = File.ReadAllBytes(file.FullName);
            if (Array.IndexOf(bytes, (byte)0) >= 0) continue;
            var rel = System.IO.Path.GetRelativePath(root, file.FullName).Replace('\\', '/');
            ws.Add(rel, System.Text.Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF'));
        }

        return ws;
    }

    private static IEnumerable<FileInfo> EnumerateFiles(DirectoryInfo dir)
    {
        foreach (var f in dir.EnumerateFiles())
        {
            // SPEC §2: symlinks SHOULD NOT be followed.
            if (f.LinkTarget is null) yield return f;
        }

        foreach (var d in dir.EnumerateDirectories())
        {
            if (FactoryLayout.IsIgnoredDirectory(d.Name) || d.LinkTarget is not null) continue;
            foreach (var f in EnumerateFiles(d)) yield return f;
        }
    }

    /// <summary>Writes dirty files back to <see cref="RootPath"/> (or <paramref name="root"/>).</summary>
    public IReadOnlyList<FactoryFile> SaveToDirectory(string? root = null, bool all = false)
    {
        root ??= RootPath ?? throw new InvalidOperationException("The workspace has no directory to save to.");
        var saved = new List<FactoryFile>();
        foreach (var f in _files.Values)
        {
            if (!all && !f.IsDirty) continue;
            var full = System.IO.Path.Combine(root, f.Path);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
            File.WriteAllText(full, f.Text);
            f.MarkSaved();
            saved.Add(f);
        }

        RootPath = root;
        return saved;
    }
}
