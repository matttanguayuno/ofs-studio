# Write the technical spec

Work with the requester to draft a technical specification before any code changes.

1. Restate the problem and the acceptance criteria in your own words.
2. Identify every repository, service, and schema the change touches.
3. Propose the smallest design that satisfies the criteria; list alternatives you rejected.
4. Write a verification plan: tests to add, checks to run, and how a reviewer confirms the result.
5. Commit the spec to `docs/specs/<issue>-<slug>.md` on a draft pull request.

Use the `spec-format` skill for structure. Never implement in this stage.
