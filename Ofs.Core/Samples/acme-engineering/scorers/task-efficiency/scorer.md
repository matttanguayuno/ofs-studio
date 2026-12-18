---
name: Task Efficiency
description: Grades whether the whole task tree reached a result without wasted loops.
scopeMode: task
labels:
  - value: efficient
    score: 1.0
    description: Each stage ran once or revisions were justified by new information.
  - value: wasteful
    score: 0.0
    description: Repeated work, unnecessary child runs, or loops without progress.
passingScore: 0.5
samplingRate: 25
---
Review the full task tree. Count revisions per stage and judge whether each one
was caused by new information (a gate answer, a review finding) or by avoidable
mistakes.
