# OFS Studio (proof of concept)

A viewer and editor for [Open Factory Spec](https://github.com/warpdotdev/open-factory-spec) (OFS) **0.2.0** factory trees, built with Uno Platform. It runs as a desktop app (Skia: Linux, Windows, macOS) and in the browser (WebAssembly).

The goal is to find out what first-class OFS support could look like in a design tool: what you can show, what you can check, and which edits are safe to make on files that people also edit by hand.

**Try it in your browser:** https://matttanguayuno.github.io/ofs-studio/ (nothing to install; the app is about 57 MB before compression, so the first load takes a few seconds. Then click the **Full example** picture, open **Blueprint** on the left and click any box in the diagram).

![Blueprint view](docs/screenshots/blueprint.png)

## What it does

**Open a factory.** The start page has three buttons, **Start from scratch**, **Open your own folder** (pick the folder that contains `factory.yaml`) and **Open from GitHub**, and a picture of each bundled sample: a full one (`acme-engineering`); an Uno Platform app's factory (`uno-app`), where every change is run and screenshotted on desktop, web, iOS and Windows before a person reviews it; a minimal one (`quickstart`); and a deliberately broken one (`needs-fixes`), which shows how errors look. Later, the **Open** menu in the top bar has the same choices and lists the samples. In Chrome and Edge, folders are opened with the File System Access API, so Save writes back to them. Firefox and Safari can open a folder too (it is read in as an upload), but they cannot write it back.

**New to AI factories?** **How it works** in the top bar (or the link on the start page) opens a one-page, picture-first explainer: an animated assembly line that follows one request from the foreman to a finished pull request, then the six parts of a factory (workers, the blueprint, automations, runners, skills and gates), each with a small drawing and the file it lives in.

![How AI factories work](docs/screenshots/learn.png)

**Parts library.** **Parts** in the top bar (or **Browse ready-made Uno parts** on the start page) shows the [Uno Platform factory components](https://github.com/matttanguayuno/factory-components), read live from GitHub. Packs come first: **App factory** (the whole flow for UI changes), **Build & check** (just the loop that makes a change and checks it on every platform) and **Weekly Uno update** (a scheduled automation). **Open as a factory** writes a pack out as a complete factory, with its flow as the blueprint and every part copied in, so it opens on the Overview like any other factory and can be changed and saved. A flow that isn't led by a foreman, such as Build & check, becomes the only stage of a blueprint led by the library's foreman, since every factory needs one. Below, every part is listed by kind (flows, workers, machines, graders, skills, automations) with what it does in plain words; click one to see its file on GitHub. Last comes the `imports/uno.yaml` file that borrows the parts instead of copying them. Any repository with a `warp-factory-component-exports.yaml` can be read the same way (`PartsLibrary` in `Ofs.Core`); the packs' names and descriptions come from its `x-displayName` and `x-description` keys.

![The parts library: three packs, then every part by kind](docs/screenshots/parts.png)

**Borrowed parts.** A factory can borrow parts instead of copying them: an `imports/<name>.yaml` file names a GitHub repository (and, if you like, a folder, a branch, a tag or a commit) and which packs or parts to take from it, and `extends` uses them (OFS §4.1). OFS Studio reads those parts from GitHub when the factory opens and shows them for real, read-only and marked in violet:

- the Overview says what the factory **Borrows from** (click it to open the import file or see the source on GitHub), and the map draws borrowed workers and runners with a "from uno" tag, and local workers that build on a borrowed one with "based on uno/…";
- the Blueprint draws borrowed stages like any others, under a note saying where they come from. They can't be changed here, but a factory can still choose who does each stage, fill in its settings and adjust its gates in `factory.yaml`; stages it changes this way say **Changed here**, and clicking one lists what changed;
- the left menu gets a **Borrowed** section with every borrowed file, which opens read-only with a link to it on GitHub;
- checks run on the whole result, so a borrowed part the import doesn't select, a missing stage or a second foreman is reported like any other problem. If the source can't be read, the Overview says why and offers **Try again**.

The [Contoso field example](https://github.com/matttanguayuno/factory-components/tree/main/examples/contoso-field) borrows its whole flow this way: open `https://github.com/matttanguayuno/factory-components/tree/main/examples/contoso-field` with **Open from GitHub**.

![A borrowed stage, with what this factory changed on it](docs/screenshots/borrowed.png)

**Open from GitHub.** Paste `owner/repo`, or any github.com link to a repository, a branch, a folder, a file or a pull request. When the repository holds several factories, you pick one; the ones that a branch or pull request changes are listed first (and a pull request that changes a single factory opens it directly). In the top bar, the branch button switches the same factory folder to another branch, and the arrow opens it on github.com. Private repositories need a token that can read the repository's contents: it is kept only while the page is open, and is sent only to GitHub.

**Propose change.** Edits to a factory opened from GitHub go back as a pull request: press **Propose change** in the top bar, check the title (it is filled in from your edits), and paste a token. The pull request lists your edits, and if the repository runs the factory check (see **Check factories on pull requests**) its comment draws them. Without write access to the repository, the pull request comes from your own copy of it (a fork), made for you. A factory opened from a pull request can take the edits as a new commit on that pull request instead. Later edits can be added to the pull request you opened. The token needs Contents and Pull requests set to "Read and write" ([make one](https://github.com/settings/personal-access-tokens/new)); like the reading token, it stays only while the page is open. **Save** keeps a copy in a folder instead.

**Compare with another branch.** **Compare** in the top bar shows what the open version changes compared with a branch you pick, including edits you have not saved. Like GitHub, a branch is compared with the point where it started, so later changes on the other branch do not show up as undone. A pull request opens on its changes. Borrowed parts are read for both versions, so a borrowed flow only shows what really changed. A comparison always opens on the blueprint, and you get:

- the blueprint with every change marked: new stages and paths in green, removed ones in red (faded, dashed), changed ones in amber. Click a stage to see each field before and after; press **Open** on a sub-workflow to see what changed inside it;
- automations drawn on the blueprint are marked the same way: new, removed or changed. Click one to see what changed and follow **See it** to its file;
- stages that are the same but use something that changed are marked in violet ("uses a change"): their worker, the worker's own skills, its runner or the stage's prompt file. Hover the tag to see what changed, or click the stage and follow **See it** to the file. Shared skills, which every worker uses, are counted once at the top rather than on every stage;
- a list of changes, grouped as Blueprint, Workers, Automations, Runners, Scorers, Webhooks, Skills, Benchmarks, Imports, Settings and Other files;
- the changed lines of any file, with a few lines around them.

![Comparing a pull request with main](docs/screenshots/compare.png)

**Back and Forward.** Every move between pages, files and diagram levels is a step in the browser's history, so its Back and Forward buttons work as on any site. On the desktop, Alt+Left and Alt+Right, or the mouse's side buttons, do the same. Leaving a factory with unsaved changes asks first.

**On a phone.** Every page fits a narrow screen. The left menu becomes a drawer behind the ☰ button in the top bar, and closes when you pick a page or a file; the top bar keeps the factory's name and icon buttons, and for a factory from GitHub, switching branch and **Compare** move into the **Open** menu. In the blueprint, tapping a stage opens its settings as a sheet over the bottom of the diagram. A file's details and problems open from **Details**, and while comparing, the list of changes opens from **List**. The same happens in a narrow desktop window.

![OFS Studio on a phone: the Overview's map as one column, the menu drawer, and a stage's settings in a sheet over the blueprint](docs/screenshots/phone.png)

**The left menu.** The factory's pages come first: **Overview**, **Blueprint**, and **Changes** while you compare. Under them, **What's inside** groups the files in sections that start closed: **Workers** (with each worker's color from the diagram, and its own skills under it), **Automations**, **Runners**, **Skills**, **More** (webhooks, scorers, benchmarks and imports) and **Source files** (`factory.yaml`, the README, stage prompts and anything else), then **Borrowed** for a factory that borrows parts. Empty sections are hidden. A closed section shows how many errors and warnings are inside it, and opening a file opens its section. Type in **Search files** to see only the files whose name or path matches; from two characters, a **Text in files** section under them also lists every line of the factory's own files (not borrowed ones) that contains the text, ignoring case, grouped by file, with its line number, and says how much matched ("4 lines in 3 files"). It searches the text as it is in the app, unsaved edits included, and lists at most 100 lines. Clicking a line opens the file at that line, and on a phone closes the drawer. When neither names nor text match, the menu says so; clearing the box brings the sections back.

![Searching for "reviewer": the reviewer worker by name, then 4 lines in 3 files](docs/screenshots/search.png)

**Overview.** Under the factory's name, **Works on** shows the repositories it changes; click one to open it on GitHub, GitLab or Bitbucket. Then a map of the factory on one page. On the left, what starts the work: automations, such as a labeled GitHub issue, a Slack mention, an alert or a schedule. In the middle, the workers that do it. On the right, the runners they run on. Dotted wires join each automation to the worker that gets its work (through the stage it starts at, if it names one), and solid wires join each worker to its runner. A runner nobody uses is faded, and anything named but not defined, such as a missing runner or an automation that points at a stage the blueprint doesn't have, is drawn in red. Below, **Checks the work** shows the scorers and benchmarks, with a gold wire to the worker whose work each one grades. Hover a card to light up its wires, and click it to open its file. Under the map, **Also in this factory** holds the blueprint and everything the map doesn't draw (skills, webhooks, integrations, imports and source files); each opens a list of its files. On a narrow screen the map becomes one column, and each card says in words what it connects to.

**Blueprint graph.** Each scope is drawn with a top-down layered layout:

- conditional transitions are numbered in evaluation order, and their `when` text is shown as a label;
- revision loops are drawn dashed, in lanes on the left;
- stages show their worker's color and whether they run *inline* in the scope worker's session or as a *child run* (SPEC §5.3);
- chips mark human gates, sub-workflows (nested scopes), prompt files, borrowed (`extends`) stages and borrowed stages this factory changed;
- automations are drawn as tags above what they start, joined to it by a dotted line: above **Start** when they hand the work to the foreman, or above a stage when they start the work there (`stage:` in the automation). Hover a tag to see what triggers it; click it to see its triggers and instructions in the side panel; double-click it to open its file. An automation that is turned off is drawn faded. Automations that hand work straight to another worker (`worker:`) skip the blueprint, so they show on the Overview's map instead;
- disconnected stages, such as ones entered only by an automation, are still drawn.

A stage that holds a sub-workflow has an **Open** button: press it (or double-click the stage) to see the stages inside. Breadcrumbs, or Back, take you up again.

To zoom, use the + and − buttons, or hold Ctrl and scroll: the diagram zooms around the pointer. In the browser this zooms only the diagram, not the whole page. Drag the background to move around.

A blueprint that `extends` one borrowed from GitHub is drawn from the borrowed file (see **Borrowed parts** above). One that extends a part OFS Studio can't read, such as Warp's built-in `warp/core@^1`, cannot be drawn: the Blueprint page says so and lists what the factory sets on it.

**Editing on the diagram.** Select a stage and:

- click the **+** under it to add the next stage (it goes in between when the stage had a single next step), then type its name;
- drag the **+** onto another stage, or onto End, to connect them;
- double-click a stage's name, or a condition label, to change it in place;
- click the worker line on a stage to choose who does it;
- press Delete (or use the small toolbar above the stage) to remove it, and Ctrl+Z or the Undo button to bring it back.

**Structured editing.** In the inspector you can also:

- rename a stage (edges that point to it are updated);
- set its display name, worker, description, prompt, inputs and outputs;
- add, retarget, reword, reorder and remove transitions;
- add or edit human gates;
- add or delete stages (deleting a stage repairs the edges that pointed to it);
- change the lead worker of the workflow or a sub-workflow.

Every edit, on the diagram or in the inspector, is a surgical text edit of `factory.yaml`: comments, key order and formatting are kept.

**Text editing.** Any file in the tree can be edited as text, with line numbers. The bar above the editor shows the file's path, and right next to it a **Copy path** button (a copy icon and the words *Copy path*) copies that path exactly as shown, such as `stages/spec.md`; after a click it reads *Copied* for 2 seconds. It works the same on a phone-size window. Every file is re-validated after a short pause, and its Details panel labels the problem list as **Problems** or **Problems (n)** as diagnostics appear.

**Validation.** Each file is checked against the official JSON Schemas (bundled from spec commit `131a6e0`). The cross-file rules of SPEC §5 are checked too: exactly one foreman, a reachable `end`, globally unique stage names, reserved names, existing runners and repositories, automation targets, scorer and benchmark consistency, skill frontmatter, and more. Messages are rewritten to be readable and point to a file and line. Clicking a problem opens the file at that line.

**Effective settings.** For each worker and automation, the app resolves inheritance (`workerDefaults` → worker → automation, SPEC §4) and shows where every value comes from.

**Save.** Writes changed files back to the folder. A sample or a new factory asks for a folder first.

| Overview | Nested scope |
|---|---|
| ![Overview](docs/screenshots/overview.png) | ![Nested scope](docs/screenshots/nested-scope.png) |

| Validation | File view with effective settings |
|---|---|
| ![Validation](docs/screenshots/validation.png) | ![Worker file](docs/screenshots/worker-file.png) |

## Check factories on pull requests

The repository is also a GitHub Action. It checks every factory in a repository the way OFS Studio does, and on a pull request it comments what changed: a diagram of the blueprint with new stages in green, removed ones in red and changed ones in amber, the list of changes, and every problem with a link to its line. Later pushes update the same comment. Problems also show on the pull request's files, and the job fails when there are errors. Each factory in the comment links to OFS Studio, which opens the pull request on its changes.

```yaml
# .github/workflows/check-factory.yml
name: Check factory
on: [pull_request, push]
permissions:
  contents: read
  pull-requests: write   # to comment
jobs:
  check:
    runs-on: ubuntu-latest
    steps:
      - uses: actions/checkout@v7
      - uses: matttanguayuno/ofs-studio@main
        with:
          path: factory        # optional: where to look (default: the whole repository), one folder per line
          # fail-on: warning   # optional: error (default), warning or never
          # comment: false     # optional: only the job summary
```

Borrowed parts (`imports`) are read from GitHub with the workflow's token. Pull requests from forks get the report in the job summary, since the default token can't comment there. This repository checks its own [`factory`](factory) with [`.github/workflows/check-factory.yml`](.github/workflows/check-factory.yml).

The same check runs from the command line:

```bash
dotnet run --project Ofs.Check -- --base ../main-copy --report report.md factory
```

`--base` is a copy of the version to compare with, `--report` writes the Markdown comment, and `--help` lists the rest. It exits with 1 when there are errors.

A link such as `https://matttanguayuno.github.io/ofs-studio/?open=<GitHub link>` opens that link in OFS Studio (add `&factory=<folder>` to pick one of several factories).

## Its own AI factory

The [`factory`](factory) folder is an AI factory that works on OFS Studio itself: label an issue `ui` and it writes acceptance criteria, makes the change, runs the desktop app to check it with screenshots, and asks a person to approve them before the pull request leaves draft. It is built from the [Uno Platform factory components](https://github.com/matttanguayuno/factory-components) and written in Warp's format (`v1alpha1`), which Warp's validator accepts. [Try it on Warp](docs/try-on-warp.md) says how to set it up, including what to give Claude Cowork.

## Layout

| Project | What it holds |
|---|---|
| `Ofs.Core` | The OFS logic as a plain `net10.0` library with no UI dependency:<br>• `Workspace` – the in-memory tree and file classification<br>• `Yaml` – parsing with line mapping and frontmatter<br>• `Model` – resources, blueprint model, effective settings<br>• `Validation` – JSON Schema checks and SPEC §5 rules<br>• `Graph` – the blueprint's layered layout and edge routing, and the factory map (what starts each worker, where it runs, what checks it)<br>• `Editing` – comment-preserving YAML edits<br>• `GitHub` – links, branches and files through GitHub's REST API, and proposing edits as a pull request (`GitHubProposal`)<br>• `Compare` – what differs between two versions of a factory, and line diffs<br>• `Parts` – a shared parts library: its packs and parts, and a pack written out as a factory<br>• `Sharing` – imports and `extends` (OFS §4.1): reading the borrowed sources and putting the parts they lend into the factory<br>• `Checking` – the factory check: finding every factory in a repository, comparing each with the base of a pull request, and writing the report (Markdown with Mermaid diagrams) and the GitHub annotations<br>• `Samples` |
| `Ofs.Check` | The factory check as a command-line tool (`ofs-check`), which `action.yml` runs. |
| `OfsStudio` | The Uno Platform app (MVVM with CommunityToolkit, Material theme with a custom palette). `Controls/BlueprintCanvas` draws the precomputed layout, and `Controls/FactoryMapView` draws the Overview's map. |
| `OfsStudio.Tests` | 113 tests for the analyzer, effective settings, layout, factory map, editor, text search, GitHub reader and pull request proposals (against an in-memory fake of GitHub), comparison, parts library, borrowed parts and the factory check (against a copy of the Uno parts in `Data/uno-parts` and of the Contoso example in `Data/contoso-field`). The editor tests re-validate every edited document. |

Because `Ofs.Core` has no UI dependency, it can be reused elsewhere, for example by Studio or a CLI linter.

Dependencies: YamlDotNet and JsonSchema.Net. The bundled schemas are MIT-licensed (`Ofs.Core/Schemas/LICENSE-open-factory-spec.txt`). The code font is DejaVu Sans Mono (`OfsStudio/Assets/Fonts/DejaVu-LICENSE.txt`).

## Build and run

You need the .NET 10 SDK. The Uno.Sdk version is pinned in `global.json`.

Desktop:

```bash
dotnet run --project OfsStudio/OfsStudio.csproj -f net10.0-desktop
```

WebAssembly (requires the `wasm-tools` workload):

```bash
dotnet publish OfsStudio/OfsStudio.csproj -f net10.0-browserwasm -c Release -o out/wasm
```

Then serve `out/wasm/wwwroot` with any static file server.

To host it below a domain root, as on GitHub Pages, add `-p:WasmShellWebAppBasePath=./` so asset URLs are relative. The live demo is published that way by `.github/workflows/deploy-pages.yml` on every push to `main`: it runs the tests, publishes the app, drops the precompressed `.br` and `.gz` copies (Pages compresses on its own), adds an empty `.nojekyll` file so that `_framework` is served, and replaces the `gh-pages` branch with the result. It can also be run by hand from the Actions tab.

Tests:

```bash
dotnet test OfsStudio.Tests/OfsStudio.Tests.csproj
```

On desktop, a folder passed as the first argument is opened at startup. For demos and screenshots, these environment variables are also read:

| Variable | Example | Effect |
|---|---|---|
| `OFS_STUDIO_OPEN` | `sample:acme-engineering`, a path or a github.com link | factory to open |
| `OFS_STUDIO_FACTORY` | `factory` | with a GitHub link: which of several factories |
| `OFS_STUDIO_VIEW` | `blueprint`, `file:workers/implementer/worker.md` | initial view |
| `OFS_STUDIO_SCOPE` | `build` | nested scope to open |
| `OFS_STUDIO_SELECT` | `spec` | stage to select |
| `OFS_STUDIO_WINDOW` | `1600x1000` | window size |

## Notes and limitations

- **Spec version.** Only OFS 0.2.0 is validated. Trees that declare another `schemaVersion`, such as Warp's runtime format `v1alpha1` used in `warp-factory-examples`, open with a warning: schema validation is skipped and structural checks still run. Warp's capitalized values (`workerRole: FOREMAN`, `codeForge: GITHUB`) are accepted, and a foreman that comes from a shared blueprint is not reported as missing.
- **Borrowed parts come from GitHub only.** Imports from GitLab, Bitbucket or another host, and Warp's built-in components (`warp/…`), are not read: their stages are shown as closed boxes and references to their workers or runners are accepted without being checked. A source is read once per visit; reopen the page to see a newer version of a branch. Saving never writes borrowed files.
- **Partial structured editing.** Fields such as `staffing`, `params`, `gateOverrides` and hooks are only editable as text.
- **Plain text editor.** There is no syntax highlighting or completion. A real editor (Monaco in the browser, or a native one) would be the next step.
- **GitHub limits.** Without a token, GitHub allows 60 API requests an hour; opening a factory takes about four, each source it borrows from three more (one when the import names a commit), and the parts library three, and file contents come from `raw.githubusercontent.com`, which does not count. The parts library uses a token typed in Open from GitHub, if there is one. Files over 1 MB, binary files and anything past 600 files are skipped. Proposing a change takes about six more requests, all with the token.
- **Save is additive.** Save writes changed and new files. It never deletes files on disk.
- **Heuristic mapping.** Diagnostics are attached to individual stages in the inspector and on the canvas by a heuristic (matching on stage name and path). The problems list itself is exact.
- **Warp's own tooling.** The spec repository shows a blueprint visualizer screenshot, but I did not check whether Warp ships an editor. This app does not reuse anything from Warp beyond the spec, its schemas and the documented semantics.
