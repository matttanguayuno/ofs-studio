// The browser's Back and Forward buttons move through the places visited in the app (pages, files, diagram levels).
// Each place gets its own history entry; its state names this page load and the place, so entries left over from
// before a reload can be told apart.
(function () {
    const session = Date.now().toString(36) + Math.random().toString(36).slice(2, 8);
    const state = function (place) { return { ofsStudio: session, place: place }; };
    globalThis.ofsStudioHistory = {
        listen: function (onMove) {
            window.addEventListener("popstate", function (e) {
                const s = e.state;
                onMove(s && s.ofsStudio === session ? s.place : -1);
            });
        },
        push: function (place) { history.pushState(state(place), ""); },
        replace: function (place) { history.replaceState(state(place), ""); },
        go: function (delta) { if (delta !== 0) history.go(delta); },
        // A web address such as ?open=<GitHub link>&factory=<folder> opens that factory: the factory check's links
        // on pull requests come here. Returns [link, folder] and takes them out of the address, so a reload or a
        // later page of the app does not open them again.
        takeOpenLink: function () {
            const url = new URL(window.location.href);
            const open = url.searchParams.get("open") || "";
            const factory = url.searchParams.get("factory") || "";
            if (open) {
                url.searchParams.delete("open");
                url.searchParams.delete("factory");
                history.replaceState(history.state, "", url.pathname + url.search + url.hash);
            }
            return [open, factory];
        },
    };
})();
