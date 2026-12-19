# contoso-field

Sample Open Factory Spec 0.2.0 tree bundled with OFS Studio: the factory of an
Uno Platform app. It shows what Uno's factory components could contain.

- An implementer that makes UI changes with Uno's documentation and App MCP.
- Three verifiers, one per machine, that run the app on desktop and WebAssembly
  (Linux), iOS (macOS) and Windows, check it with `uno-devserver app`, and take
  screenshots. A failed check sends the work back to the implementer.
- A person compares the before and after screenshots at a gate before the pull
  request leaves draft.
- A weekly automation that moves the app to the latest Uno Platform release and
  runs it through the same checks.

Here every part is written out in this folder. The same parts are also published
as shared components at https://github.com/matttanguayuno/factory-components,
where `examples/contoso-field` is this factory rebuilt by importing them.
