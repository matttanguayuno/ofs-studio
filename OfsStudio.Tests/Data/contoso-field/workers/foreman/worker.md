---
extends: uno/foreman
requiredRepos:
  - owner: contoso
    name: field-app
params:
  additional_instructions:
    text: >-
      The app is Contoso Field. Its users are technicians on phones and tablets,
      so check every change at phone width too.
---
