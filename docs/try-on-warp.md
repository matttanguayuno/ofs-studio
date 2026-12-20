# Try OFS Studio's factory on Warp

The [`factory`](../factory) folder holds an AI factory that works on OFS Studio itself.
It is built from the [Uno Platform factory components](https://github.com/matttanguayuno/factory-components)
and written in Warp's format, so Warp Factories can run it.

**What it does when you send it a request:**

1. **Triage.** The foreman reads the request and writes what "done" looks like.
2. **Build & check.** A worker makes the change and opens a draft pull request. A second
   worker runs the desktop app, checks the change and takes before and after screenshots.
   It also builds the web version. If a check fails, the work goes back to the first worker.
3. **Visual review.** Warp asks *you* to look at the screenshots and approve them.
4. **Hand off.** The pull request is marked ready. It never merges: you do.

**It costs Warp credits.** One small request should be enough to see if it works.

## What to give Claude Cowork

Copy everything in the box below into Claude Cowork. Stay nearby: it will ask you
to sign in and to approve the screenshots.

```text
Please help me try an AI factory on Warp Factories, step by step, in my browser.

The factory is in the "factory" folder of my GitHub repository
matttanguayuno/ofs-studio (https://github.com/matttanguayuno/ofs-studio/tree/main/factory).
It works on OFS Studio, an Uno Platform app. Instructions for this try-out:
https://github.com/matttanguayuno/ofs-studio/blob/main/docs/try-on-warp.md

Rules:
- I sign in to Warp and GitHub myself. Never type a password or a key for me.
- Don't buy anything, add credits, or change my Warp plan. If something needs that, stop and tell me.
- Don't connect anything other than the matttanguayuno/ofs-studio repository (no Slack, Linear or other repositories).
- Send only the one test request below.
- When the factory asks for a visual review, show me the screenshots and let me decide. Never approve for me.
- Never merge a pull request.
- If Warp shows an error, stop and copy it for me word for word. Don't change the factory files yourself.

Steps:
1. Open https://platform.warp.dev and ask me to sign in.
2. Find which Warp Factories plan my team is on (Start, Scale or Enterprise).
3. If it is Scale or Enterprise:
   - In the sidebar click "Create factory", choose "Link an existing factory definition", then GitHub.
   - Pick the account matttanguayuno and the repository ofs-studio.
     If Warp can't see the repository, ask me to give Warp's GitHub app access to it.
   - Factory folder: factory. Branch: leave it empty.
   - Click "Link and create factory" and wait until the setup summary says the sync worked.
4. If it is the Start plan (it can't link a folder from GitHub):
   - Create a factory: connect GitHub, choose only the repository matttanguayuno/ofs-studio,
     and name the factory exactly: ofs-studio
   - Open the factory's definition and replace its files with the files from the "factory"
     folder of the repository, keeping the same file names and folders:
     factory.yaml, workers/foreman/worker.md, workers/implementer/worker.md,
     workers/verifier/worker.md, runners/linux.yaml, scorers/ui-quality/scorer.md,
     skills/uno-app-checks/SKILL.md, automations/ui-issue/automation.md.
     Remove the files Warp put there that are not in that list. Save.
5. Send the test request: in the sidebar click "New Chat", pick the ofs-studio factory, and send:
   "In the file editor, when a file has no problems, show a small green check mark
   before the words 'No problems in this file.'"
6. Follow it under "Runs". When it waits for the visual review, show me the screenshots.
7. When it finishes, or if it stops, write me a short report:
   - which plan, and which way you set it up (step 3 or 4)
   - did Warp accept the factory? Copy any error word for word.
   - what happened at each stage: Triage, Build & check, Visual review, Hand off
   - the link to the pull request, and the screenshots
   - roughly how long it took and how many credits it used, if Warp shows it
   - anything that went wrong, such as the app failing to start or a check that could not run
```

## Things that might go wrong

- **"Can't access matttanguayuno/ofs-studio".** Warp's GitHub app needs access to the
  repository. GitHub asks you to approve this.
- **The app checks can't start.** The checks use Uno's tools to run the app on a Linux
  machine with a screen. If Uno asks for a sign-in there, or the app won't open, the report
  will say so. That is useful to know too.
- **No Uno license on the machine.** The workers read it from the Warp secret
  `UNO_STUDIO_API_KEY` (Settings, then Secrets), which holds your Uno Platform license as
  base64. Without it, Uno's app tools are not offered. See the factory's
  [README](../factory/README.md#what-the-linux-machine-needs-on-warp).
- **No web browser on Warp's machine.** The web version is then only built, not opened.
  The desktop version is still checked and screenshotted.
- **The Start plan's editor looks different from these steps.** Cowork should describe
  what it sees and ask you.

## Why the factory is written out in full

The [factory components](https://github.com/matttanguayuno/factory-components) are written
to the Open Factory Spec, so other factories can borrow them. Warp Factories today:

- reads `schemaVersion: v1alpha1` files, not the spec's `0.2.0`, and wants worker roles and
  code forges in capitals (`IMPLEMENT`, `GITHUB`);
- borrows parts only from Warp's own library, not from another GitHub repository.

So this folder holds copies of the parts, adjusted for OFS Studio. Warp's validator
(`scripts/validate_factory_files.py` in
[warp-factory-examples](https://github.com/warpdotdev/warp-factory-examples)) accepts it,
and OFS Studio opens it with no errors.
