// Opening a folder in browsers without the File System Access API (Firefox, Safari):
// a hidden <input webkitdirectory> asks for a folder and hands back the text files in it.
globalThis.ofsStudio = {
    hasFolderPicker: function () {
        return typeof globalThis.showDirectoryPicker === "function";
    },

    // Resolves to JSON {name, files: [{path, text}]}, or to "" when the user cancels.
    uploadFolder: function () {
        const ignored = new Set([".git", "node_modules", "bin", "obj", ".vs", ".idea"]);
        const textExtensions = new Set(["yaml", "yml", "md", "json", "txt", "py", "sh", "js", "ts", "toml", "cfg", "ini", ""]);
        return new Promise(function (resolve, reject) {
            const input = document.createElement("input");
            input.type = "file";
            input.webkitdirectory = true;
            input.multiple = true;
            input.style.display = "none";
            document.body.appendChild(input);

            let settled = false;
            const finish = function (value, error) {
                if (settled) return;
                settled = true;
                input.remove();
                window.removeEventListener("focus", onFocus);
                if (error) reject(error); else resolve(value);
            };

            // Older browsers do not send "cancel": treat focus coming back with nothing chosen as a cancel.
            const onFocus = function () {
                setTimeout(function () { if (!input.files || input.files.length === 0) finish(""); }, 1500);
            };

            input.addEventListener("cancel", function () { finish(""); });
            input.addEventListener("change", async function () {
                try {
                    const files = [];
                    let name = "";
                    for (const file of Array.from(input.files || [])) {
                        const parts = (file.webkitRelativePath || file.name).split("/");
                        name = parts[0];
                        const rel = parts.slice(1);
                        if (rel.length === 0 || rel.slice(0, -1).some(function (d) { return ignored.has(d); })) continue;
                        const fileName = rel[rel.length - 1];
                        const dot = fileName.lastIndexOf(".");
                        const ext = dot > 0 ? fileName.substring(dot + 1).toLowerCase() : "";
                        if (!textExtensions.has(ext) || file.size > 1000000) continue;
                        files.push({ path: rel.join("/"), text: await file.text() });
                    }
                    finish(JSON.stringify({ name: name, files: files }));
                } catch (e) {
                    finish(null, e);
                }
            });

            window.addEventListener("focus", onFocus, { once: true });
            input.click();
        });
    },
};
