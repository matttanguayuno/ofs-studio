---
displayName: Sentry crash hotfix
stage: hotfix
triggers:
  - provider: webhook
    event: received
    filter:
      webhook: sentry
      level: fatal
---
A fatal crash was reported by Sentry. Investigate it with the crash-investigation
skill before proposing a fix.
