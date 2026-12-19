using Ofs.Core.Workspace;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace OfsStudio.Services;

/// <summary>Loads and saves Factory trees through <see cref="StorageFolder"/>, which works on desktop and in the browser.</summary>
public static class WorkspaceStorage
{
    private const int MaxFileBytes = 1_000_000;

    private static readonly string[] TextExtensions =
        [".yaml", ".yml", ".md", ".json", ".txt", ".py", ".sh", ".js", ".ts", ".toml", ".cfg", ".ini", ""];

    /// <summary>False in browsers without a folder picker (Firefox, Safari): folders can be read there, not written.</summary>
    public static bool CanPickFolders =>
#if __WASM__
        BrowserFolder.HasFolderPicker();
#else
        true;
#endif

    /// <summary>Asks for a factory folder and reads it. Returns null when the user cancels.</summary>
    public static async Task<FactoryWorkspace?> OpenAsync()
    {
#if __WASM__
        if (!CanPickFolders) return await BrowserFolder.UploadAsync();
#endif
        var folder = await PickFolderAsync();
        return folder is null ? null : await LoadAsync(folder);
    }

    public static async Task<StorageFolder?> PickFolderAsync()
    {
        // Not ComputerFolder: in the browser it becomes an empty "startIn", which Chrome rejects without showing a picker.
        var picker = new FolderPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
        picker.FileTypeFilter.Add("*");
#if WINDOWS && !HAS_UNO
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
#endif
        return await picker.PickSingleFolderAsync();
    }

    public static async Task<FactoryWorkspace> LoadAsync(StorageFolder folder)
    {
        var ws = new FactoryWorkspace(folder.Name, string.IsNullOrEmpty(folder.Path) ? null : folder.Path) { Tag = folder };
        await LoadFolderAsync(ws, folder, "");
        return ws;
    }

    private static async Task LoadFolderAsync(FactoryWorkspace ws, StorageFolder folder, string prefix)
    {
        foreach (var file in await folder.GetFilesAsync())
        {
            if (!TextExtensions.Contains(Path.GetExtension(file.Name).ToLowerInvariant())) continue;
            var props = await file.GetBasicPropertiesAsync();
            if (props.Size > MaxFileBytes) continue;
            var text = await FileIO.ReadTextAsync(file);
            if (text.Contains('\0')) continue;
            ws.Add(prefix + file.Name, text.TrimStart('\uFEFF'));
        }

        foreach (var sub in await folder.GetFoldersAsync())
        {
            if (FactoryLayout.IsIgnoredDirectory(sub.Name)) continue;
            await LoadFolderAsync(ws, sub, prefix + sub.Name + "/");
        }
    }

    /// <summary>Writes dirty files (or all files) to the workspace's folder.</summary>
    public static async Task<int> SaveAsync(FactoryWorkspace ws, StorageFolder? target = null, bool all = false)
    {
        var root = target ?? ws.Tag as StorageFolder;
        if (root is null && ws.RootPath is { } path)
        {
            // Opened from the command line: write directly.
            return ws.SaveToDirectory(path, all).Count;
        }

        if (root is null) throw new InvalidOperationException("Choose a folder to save the factory to.");
        var count = 0;
        foreach (var f in ws.Files.Where(f => all || f.IsDirty).ToList())
        {
            var parts = f.Path.Split('/');
            var folder = root;
            foreach (var dir in parts[..^1])
            {
                folder = await folder.CreateFolderAsync(dir, CreationCollisionOption.OpenIfExists);
            }

            var file = await folder.CreateFileAsync(parts[^1], CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteTextAsync(file, f.Text);
            f.MarkSaved();
            count++;
        }

        ws.Tag = root;
        ws.DisplayName = root.Name;
        return count;
    }
}
