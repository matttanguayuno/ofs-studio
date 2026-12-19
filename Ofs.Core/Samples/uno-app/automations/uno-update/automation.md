---
displayName: Weekly Uno update
stage: change
triggers:
  - provider: schedule
    event: cron_fired
    schedule:
      name: monday-morning
      cron: "0 6 * * 1"
---
Move the app to the latest stable Uno Platform release: update the Uno.Sdk
version in global.json, fix any build breaks, and run the same checks on every
platform. Skip the week if the app is already on the latest release.
