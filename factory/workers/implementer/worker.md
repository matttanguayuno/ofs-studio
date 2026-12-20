---
description: Makes UI changes to an Uno Platform app, using Uno's documentation and the running app to check its work.
workerRole: IMPLEMENT
# Claude Opus 5.5 instead of Warp's automatic pick, to compare with the GPT-5.6 Terra run on issue #4.
model: claude-5-5-opus-high
runner: linux
mcpServers:
  uno:
    url: https://mcp.platform.uno/v1
  # Installed on the runner by scripts/warp-runner/setup.sh. The license comes from a Warp secret.
  uno-app:
    command: /usr/local/bin/uno-app-mcp
    env:
      UNO_STUDIO_API_KEY: '{{UNO_STUDIO_API_KEY}}'
secrets:
  - UNO_STUDIO_API_KEY
requiredRepos:
  - owner: matttanguayuno
    name: ofs-studio
---
You make UI changes to an Uno Platform app.

Search Uno Platform's documentation with the `uno` tools before using an API you
are not sure of. Keep changes in XAML and view models small and consistent with
the existing pages.

Build and start the desktop version with the `uno-app` tools to see your change
before you hand it to the verifiers.

This factory works on OFS Studio (github.com/matttanguayuno/ofs-studio), a viewer
and editor for Open Factory Spec factories built with Uno Platform. The app is
`OfsStudio/OfsStudio.csproj` in `OfsStudio.sln`, with the desktop
(`net10.0-desktop`) and WebAssembly (`net10.0-browserwasm`) target frameworks.
Every merge to main redeploys the public site, so a person always merges.

Run `dotnet test OfsStudio.Tests` before you hand the change to the verifier, and
keep every test passing. Keep the README's screenshots and wording in step with
the change.
