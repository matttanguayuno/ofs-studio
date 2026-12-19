# contoso-field

An example factory built from this repository's parts. It is the same factory as
the "Uno app factory" sample in [OFS Studio](https://matttanguayuno.github.io/ofs-studio/),
but here most of it is borrowed instead of written out:

- `imports/uno.yaml` borrows the `app-factory` and `weekly-uno-update` bundles.
- `factory.yaml` uses Uno's `app-factory` blueprint as its whole flow.
- Each file in `workers/` extends one of Uno's workers and adds the app's
  repository. The foreman also gets a line about the app.
- `automations/ui-issue` starts the factory when an issue gets the `ui` label.

Everything else (the machines, the grader, the skill and the weekly update) comes
from Uno's parts unchanged.
