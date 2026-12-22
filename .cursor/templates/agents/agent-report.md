# Agent report (final message of a cloud agent)
English. Rules: [cloud agents](../../elements/cloud-agents.md#during-the-run). A QUESTION turn does not post this report: its final message is the [question](question.md) block, whose only final line is `RESULT blocked`.

```markdown
RESULT <issue #NN> <column>: done | partial
Deliverable: <PR URL + head sha | section text below | review verdict>
What changed: <short list>
Tests: <added or updated; CI status>
Acceptance check: <each acceptance item: met / not met>
Screenshots: <frontend slice: before/after of every touched screen, desktop, and mobile when the layout changed, linked from the PR; otherwise n/a>
Сверх задачи: <frontend slice: what was improved beyond the items and why, or "none"; otherwise n/a>
Temporary solutions: <each agreed temporary solution or deferral this work leaves: `TODO(#N)`, what is temporary, why, the removal condition; or "none">
Smells: <a real defect, risk, smell or workaround outside the task, with a severity (serious or medium); a workaround with file, line and the suggested proper fix; or "none">  (do not invent findings)
Open doubts: <non-blocking list or "none">  (a blocking doubt is a QUESTION instead of this report)
Doc- page: <Крупная: name to draft after merge | Малая: name, draft text is in the PR | «вики не затронута» | n/a>
<Section text (Russian), when the deliverable is text>
```
