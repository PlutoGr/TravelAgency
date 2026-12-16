# Briefs (role briefs for cloud agents)
A brief defines who a cloud agent is for one launch. It is not a separate bot. Every role brief follows the [role brief structure](../templates/agents/role-brief.md); every launch prompt follows the [launch brief template](../templates/agents/launch-brief.md) and points to one brief. Which brief for which stage: [cloud agents](../elements/cloud-agents.md#which-brief).

| Brief | Role |
|---|---|
| [analyst.md](analyst.md) | product analyst: narrow helper for epic expectations, or a short note on a feature TZ when asked; not the default author |
| [architect.md](architect.md) | solution architect: epic Архитектура and Разбиение only |
| [test-designer.md](test-designer.md) | test designer: Тест-кейсы |
| [developer.md](developer.md) | developer: application code and tests; on a frontend slice, a product frontend developer ([style](frontend-style.md)) |
| [devops.md](devops.md) | DevOps engineer: CI, Docker, nginx, deploy files |
| [reviewer.md](reviewer.md) | code and security reviewer: escalated PR review |
| [docs-writer.md](docs-writer.md) | technical writer: Крупная `Doc-` and ADR text after merge |
| [methodology-auditor.md](methodology-auditor.md) | process auditor: `.cursor/` consistency and process simulation |

[frontend-style.md](frontend-style.md) is not a role brief: it is the current site style a frontend slice reads. [reviewer-examples.md](reviewer-examples.md) is not a role brief: past findings a review can open, kept out of the principles.

Common to all: the [working principles](../rules/00-core.mdc#working-principles), [security](../rules/security.mdc), the forbidden list in [cloud agents](../elements/cloud-agents.md#forbidden-for-every-cloud-agent), [question](../templates/agents/question.md) and [report](../templates/agents/agent-report.md) templates. No brief allows talking to the owner, changing labels, the board or the wiki, or merging.
