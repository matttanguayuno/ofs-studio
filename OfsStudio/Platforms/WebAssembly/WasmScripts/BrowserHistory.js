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
    };
})();
