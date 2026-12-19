---
name: uno-app-checks
description: Run an Uno Platform app, check acceptance criteria on the running app, and take screenshots, with the uno-devserver app command.
---

# Checking a running Uno app

`uno-devserver app` runs one App MCP tool and exits with a code you can test:
0 means it worked; 1 means the tool failed, nothing matched, an `assert` failed or
a `wait` timed out; 2 means bad arguments or a tool this version does not offer.

Run these commands from the folder that holds the app's solution (`.sln` or
`.slnx`), or add `--solution-dir <path>`.

1. Start the DevServer once. (When `app` has to start it for you, piping its
   output can hang until the DevServer exits.)

   ```bash
   uno-devserver start
   ```

2. Start the app for the target framework you were given, and wait until it is
   ready. The project is the `.csproj` that uses `Uno.Sdk`; use a target
   framework that its `TargetFrameworks` lists.

   ```bash
   uno-devserver app start --projectPath OfsStudio/OfsStudio.csproj --targetFramework net10.0-desktop
   uno-devserver app wait --ready --timeoutSeconds 180
   ```

3. Read the visual tree to find the elements the acceptance criteria name:

   ```bash
   uno-devserver app tree
   ```

4. Check each criterion. A failed `assert` exits with 1:

   ```bash
   uno-devserver app assert --automationId SaveButton
   uno-devserver app assert --automationId JobRow --count 3
   ```

   `uno-devserver app tools` lists the tools this App MCP version offers. If it
   has no `find` tool, `assert` is not available either: check the criteria in
   the output of `app tree` instead.

5. Take a screenshot of each screen you checked:

   ```bash
   uno-devserver app screenshot --fileType png --out screenshots/after-jobs-list.png
   ```

6. Close the app: `uno-devserver app close`.

Report pass or fail for each criterion, with the screenshot that shows it. For
"before" screenshots, run the same steps on the main branch first, and save them
as `screenshots/before-<screen>.png`.
