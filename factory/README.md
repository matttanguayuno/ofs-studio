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
