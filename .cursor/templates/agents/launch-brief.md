# Launch brief (cloud agent prompt)
Every cloud launch prompt is filled from this template, in English. About 50-100 lines, not counting the task-page text. The prompt carries what the task needs: it does not say "read everything", and it does not paste the rule set, the lifecycle, or unrelated guides. Documentation is a link, opened only when the note says so. Rules: [cloud agents](../../elements/cloud-agents.md).

```markdown
Role: `.cursor/briefs/<role>.md#principles` and the common principles in `.cursor/rules/00-core.mdc#working-principles`. Also `.cursor/rules/security.mdc`.
Task: issue #<NN> «<title>», <Epic|Feature|bug-feature|non-product>, column «<column>».

1. Task and TZ (about 15-30 lines):
Goal: <what the owner wants, in one or two lines>
Acceptance:
- <action, starting data, observable result>
Out of scope:
- <what this pass does not include>
Decisions already taken:
- <«Решения» row, or "none">
Stage exit: <paste the stage exit gate, including the `Тесты` line when the task has one>

2. Project overview: paste `.cursor/project.md#overview` and `#current-product-facts` (the overview is 8-12 lines). Do not paste the rest of that file.

3. Principles (about 15-20 lines): paste the common principles and this role's `## Principles`. Paste the text. A frontend slice pastes the frontend principles; a backend slice pastes the backend principles; a mixed slice pastes both.

4. Project notes (2-5 lines): paste this role's `## Project notes`.

5. How to work and what to return (about 5-8 lines):
- Before starting, open the role brief's Bar, Boundaries, and When blocked. Do not read the rest of the brief.
- Deliverable: <PR from branch `<type/NN-slug>` per `.cursor/templates/github/pull-request.md`, ready only when the ready predicate in `.cursor/lifecycle/10-review-and-merge.md` holds | ready Russian section text per the named template, no wiki push | review verdict>
- Report: `.cursor/templates/agents/agent-report.md`. A real smell, with severity; do not hunt.
- Blocking doubt: do the work that does not depend on it, state assumptions, ask with `.cursor/templates/agents/question.md`, and end with `RESULT blocked`. Do not invent the decision.

6. Open only when needed (a link plus when to open it, not a pile to read):
- The feature page, and the epic section the task names: only the sections the task points at, when the work needs that expectation or behavior.
- A `Doc-` page: when the task changes behavior that page describes.
- The stage file: the exit gate is already pasted above. Open the file for the procedure when writing the result.
- The commit and pull-request templates: when writing the commit or the PR.
- `.cursor/briefs/frontend-style.md`: on any task that changes the interface.
- Neighbouring modules and tests: as the work reaches them.
- `.cursor/briefs/reviewer-examples.md`: the reviewer and the orchestrator, when checking that area.

Boundaries:
- Everything in «Forbidden for every cloud agent» (`.cursor/elements/cloud-agents.md#forbidden-for-every-cloud-agent`) and in the role brief's Boundaries.
Token thrift: this prompt is the brief. Minimal diff, stop when acceptance holds. On a frontend slice, coherence of the touched screens is in scope (the developer brief), not a drive-by.
```
