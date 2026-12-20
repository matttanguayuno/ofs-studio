# OFS Studio's own factory

An AI factory that works on OFS Studio itself. Label a GitHub issue `ui` and it:

1. writes acceptance criteria for the request,
2. makes the change and opens a draft pull request,
3. runs the desktop version, checks it and takes before and after screenshots, and builds
   the web version (it opens it too when the machine has a browser),
   going back to step 2 until every check passes,
4. asks a person to approve the screenshots, then marks the pull request ready.
   It never merges.

It is built from the [Uno Platform factory components](https://github.com/matttanguayuno/factory-components):
the workers, the Linux machine, the grader and the skill are copied from there. It is
written in Warp's format (`schemaVersion: v1alpha1`, roles and code forges in capitals)
because Warp Factories does not yet accept the Open Factory Spec's `0.2.0` files or
parts borrowed from another repository. Warp's validator accepts these files.

To run it, create a factory in Warp from this folder: see
[Try it on Warp](../docs/try-on-warp.md).

## What the Linux machine needs on Warp

The first run on Warp stopped while the machine was set up. These changes, taken from
the Uno Lab factory that already works on Warp, fix that and the next likely problems:

- **The machine.** `runners/linux.yaml` uses Warp's own image (`warpdotdev/dev-base`),
  because Warp runs setup as a regular user and that image has `sudo`. The setup itself
  is [`scripts/warp-runner/setup.sh`](../scripts/warp-runner/setup.sh).
- **The Uno license.** Uno's App MCP needs a signed-in Uno account. The workers get it
  from the Warp secret `UNO_STUDIO_API_KEY`, which holds the license as base64.
- **Whole numbers.** Warp sends 914 as 914.0, which the App MCP rejects. The
  `uno-app-mcp` launcher passes the workers' calls through a small fix.
- **Hot Design.** With a Pro license it opens at launch and covers the app, so the app
  starts without it (`App.xaml.cs`).
