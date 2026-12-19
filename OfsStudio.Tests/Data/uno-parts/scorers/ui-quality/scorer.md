---
name: UI Change Quality
description: Grades whether a UI change does what was asked on every platform, judged from the verifiers' screenshots and reports.
stages:
  - make-change
labels:
  - value: matches_request
    score: 1.0
    description: Every acceptance criterion passed on every platform, and the screenshots show nothing broken nearby.
  - value: minor_issues
    score: 0.5
    description: The change works, but a screenshot shows a small layout or styling problem on at least one platform.
  - value: wrong
    score: 0.0
    description: An acceptance criterion failed, a platform was not checked, or the change broke another screen.
passingScore: 0.8
samplingRate: 100
---
# Rubric

Judge the change from evidence, not from the implementer's summary:

1. Read the acceptance criteria written at triage.
2. Look at the verifiers' reports and screenshots for desktop, WebAssembly, iOS and Windows.
3. Return `matches_request` only when every criterion passed on every platform.
   Return `minor_issues` for small visual problems, and `wrong` when a criterion
   failed or a platform is missing.
