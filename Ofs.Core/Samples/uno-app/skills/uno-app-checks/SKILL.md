---
name: uno-app-checks
description: Run an Uno Platform app, check acceptance criteria on the running app, and take screenshots, with the uno-devserver app command.
---

# Checking a running Uno app

`uno-devserver app` runs one App MCP tool and exits with a code you can test:
0 means it worked, 1 means the check failed, 2 means bad arguments.

1. Start the app for the target framework you were given, and wait until it is ready:

   ```bash
   uno-devserver app start --projectPath src/ContosoField/ContosoField.csproj --targetFramework net10.0-desktop
   uno-devserver app wait --ready --timeoutSeconds 180
   ```

2. Read the visual tree to find the elements the acceptance criteria name:

   ```bash
   uno-devserver app tree
   ```

3. Check each criterion. A failed `assert` exits with 1:

   ```bash
   uno-devserver app assert --automationId SaveButton
   uno-devserver app assert --automationId JobRow --count 3
   ```

4. Take a screenshot of each screen you checked:

   ```bash
   uno-devserver app screenshot --fileType png --out screenshots/after-jobs-list.png
   ```

5. Close the app: `uno-devserver app close`.

Report pass or fail for each criterion, with the screenshot that shows it.
For "before" screenshots, run the same steps on the main branch first.
