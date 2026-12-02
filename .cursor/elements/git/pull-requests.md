# Pull requests
Template: [pull request](../../templates/github/pull-request.md), mirrored by `.github/pull_request_template.md` (keep both in sync).

- **Who opens:** the cloud agent doing Разработка; a regular PR into `main`. **Who merges:** only the orchestrator ([review and merge](../../lifecycle/10-review-and-merge.md)).
- Title = commit title without the number.
- Sections: «Что сделано», «Зачем», «Как это работает» (simple example first), «Как проверить», «Документация» (Крупная: `Doc-` page name, text after merge; Малая: page name and the draft text; or «вики не затронута»), «Задача» (`#NN` only, or «без задачи» for a rare docs or process PR with no tracker task; nothing for Dependabot). A frontend slice also keeps «Сверх задачи» and, when there is one, «Предложения», and puts before/after screenshots under «Как проверить». Any other PR deletes those two sections. Tick template checkboxes that hold.
- Never `closes`/`fix`/`fixes`: merge must not auto-close the issue. Do not call `addCloseIssueReferences`, do not attach closedBy before acceptance. The close workflow matches a merged PR by the branch segment and/or `#NN` in the title or body. A missing `#NN` on a tracked task is fixed in the PR text, not with `addCloseIssueReferences`.
- Behaviour, API, contract, settings or infra change: «Документация» names the page. Малая puts the draft in the PR; Крупная leaves the text for after merge. The wiki is published only after merge ([Doc- after merge](../../lifecycle/12-docs-after-merge.md)).
- Russian and impersonal ([templates](../../templates/README.md#russian-and-impersonal)).
- Strip Cursor PR-body markers and the «Open in Cursor» footer before review.
- Review threads: [review replies](../../templates/github/review-replies.md). Escalated verdict: [review verdict](../../templates/github/review-verdict.md).
- Post to the owner only the merge notice, a blocker or a decision question, not progress.
