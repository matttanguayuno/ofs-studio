---
stage: deploy
model: claude-haiku-4-5
triggers:
  - provider: schedule
    event: cron_fired
---
Run the nightly deployment.
