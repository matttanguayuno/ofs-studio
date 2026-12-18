---
triggers:
  - provider: github
    event: issue_labeled
    filter:
      repos: [acme/webapp]
      labels:
        in: [factory]
---
Implement the labeled issue and link the pull request back to it.
