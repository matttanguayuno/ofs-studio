---
displayName: UI issue labeled
triggers:
  - provider: github
    event: issue_labeled
    filter:
      repos:
        - contoso/field-app
      labels:
        in:
          - ui
---
Pick up the labeled issue and guide it through the blueprint. Link the pull
request and the screenshots back to the issue.
