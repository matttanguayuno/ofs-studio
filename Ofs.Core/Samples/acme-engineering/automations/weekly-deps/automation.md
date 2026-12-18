---
displayName: Weekly dependency audit
worker: implementer
model: claude-haiku-4-5
triggers:
  - provider: schedule
    event: cron_fired
    schedule:
      name: monday-morning
      cron: "0 14 * * 1"
---
Audit dependencies in both services. Open one pull request per repository that
bumps patch and minor versions with passing checks; list major upgrades instead.
