---
displayName: Slack mention intake
triggers:
  - provider: slack
    event: app_mention
    filter:
      channels:
        - eng-requests
---
Treat the Slack thread as the request. Ask clarifying questions in the thread
before starting, and post the result there when the work is done.
