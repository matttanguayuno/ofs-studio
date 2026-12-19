#if __WASM__
using System.Runtime.InteropServices.JavaScript;
using System.Text.Json;
using Ofs.Core.Workspace;

namespace OfsStudio.Services;

/// <summary>Opens a folder in browsers that have no folder picker (see WasmScripts/FolderUpload.js).</summary>
internal static partial class BrowserFolder
{
    [JSImport("globalThis.ofsStudio.hasFolderPicker")]
    internal static partial bool HasFolderPicker();

    [JSImport("globalThis.ofsStudio.uploadFolder")]
    private static partial Task<string> UploadFolderJsonAsync();

    /// <summary>Asks for a folder and reads its text files. Returns null when the user cancels.</summary>
    internal static async Task<FactoryWorkspace?> UploadAsync()
    {
        var json = await UploadFolderJsonAsync();
        if (string.IsNullOrEmpty(json)) return null;
        using var doc = JsonDocument.Parse(json);
        var ws = new FactoryWorkspace(doc.RootElement.GetProperty("name").GetString() ?? "folder");
        foreach (var f in doc.RootElement.GetProperty("files").EnumerateArray())
        {
            var text = f.GetProperty("text").GetString() ?? "";
            if (text.Contains('\0')) continue;
            ws.Add(f.GetProperty("path").GetString()!, text.TrimStart('\uFEFF'));
        }

        return ws;
    }
}
#endif
