#if __WASM__
using System.Runtime.InteropServices.JavaScript;
using OfsStudio.ViewModels;

namespace OfsStudio.Services;

/// <summary>Writes the app's places into the browser's history (see WasmScripts/BrowserHistory.js).</summary>
internal sealed partial class BrowserHistory : IBrowserHistory
{
    /// <summary>Calls back with the place id of the entry the browser moved to, or -1 for one this page did not make.</summary>
    [JSImport("globalThis.ofsStudioHistory.listen")]
    internal static partial void Listen([JSMarshalAs<JSType.Function<JSType.Number>>] Action<int> onMove);

    [JSImport("globalThis.ofsStudioHistory.push")]
    private static partial void PushEntry(int place);

    [JSImport("globalThis.ofsStudioHistory.replace")]
    private static partial void ReplaceEntry(int place);

    [JSImport("globalThis.ofsStudioHistory.go")]
    private static partial void GoBy(int delta);

    /// <summary>The GitHub link and factory folder of a web address such as ?open=…&amp;factory=…, read once.</summary>
    [JSImport("globalThis.ofsStudioHistory.takeOpenLink")]
    [return: JSMarshalAs<JSType.Array<JSType.String>>]
    internal static partial string[] TakeOpenLink();

    public void Push(int place) => PushEntry(place);

    public void Replace(int place) => ReplaceEntry(place);

    public void Go(int delta) => GoBy(delta);
}
#endif
