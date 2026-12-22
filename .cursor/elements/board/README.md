# Board
One private GitHub Project titled «Задачи», at `PlutoGr/projects/2`. One Status field. Every Status option is visible on that board. Columns = route stages = `статус:*` labels. The label on the issue is the FSM state and the source of truth; wiki pages carry no status line.

If the live project title is not «Задачи», the orchestrator renames it to «Задачи».

## Access and how to set Status
- The default `gh` token has no Projects access (403). Board reads and writes use the classic token in `/home/box/shared/travelagency/secrets/GH_PROJECT_TOKEN` (scopes `project` and `repo`). Never print its value or write it to logs or files; pass it per command, for example `GH_TOKEN="$(cat /home/box/shared/travelagency/secrets/GH_PROJECT_TOKEN)" gh api graphql ...`, without echoing it.
- Project: user `PlutoGr`, projectV2 number 2, id `PVT_kwHOAwCr0M4BlcPE`. Status field id `PVTSSF_lAHOAwCr0M4BlcPEzhkJHcE`.
- On every change of the `статус:*` label, in the same step, set the card Status with GraphQL `updateProjectV2ItemFieldValue(input:{projectId, itemId, fieldId, value:{singleSelectOptionId}})`. Find the item id from the issue (`projectItems`) or by listing the project items. If the open issue has no card, add it with `addProjectV2ItemById` and then set Status. After the write, read the card back and confirm the column.
- Label to column (Status option id):

| Label | Column | Option id |
|---|---|---|
| `статус: очередь` | Очередь | `d06a943d` |
| `статус: бизнес-анализ` | Бизнес-анализ | `468f4f9a` |
| `статус: архитектура` | Архитектура | `90428645` |
| `статус: разбиение` | Разбиение | `255ae9bc` |
| `статус: тест-кейсы` | Тест-кейсы | `a4dbefb9` |
| `статус: разработка` | Разработка | `0a429887` |
| `статус: в работе` | В работе | `f1ec85f1` |
| `статус: приёмка` | Приёмка | `6b9053b8` |
| `статус: демо` | Демо | `79073368` |
| `статус: готово` (also every closed issue) | Готово | `c0157822` |
| `статус: удержание` | Удержание | `76fc4b35` |

- A new issue is added to the project by the built-in project automation, and the built-in workflow «Item added to project» sets its Status to Очередь (checked 2026-12-22 on #537 and #538). `board_order.py` stays disabled. Intake reads the card back and sets Очередь by hand only if it is missing; every later Status change is made by hand in the same step as the `статус:*` label. The weekly audit compares every card Status with the issue label and fixes mismatches.

## Who changes what
- **Only the orchestrator** sets `статус:*` on every enter/advance, sets field «Приоритет» ([queue priority](queue-priority.md)), and sets the board Status to the same column name **in the same step**. Nobody else, including cloud agents, Cursor Automations and workflows.
- Entering a column triggers the stage ([FSM](../../orchestrator.md#2-process-as-a-finite-state-machine), [columns](columns/README.md)).
- Do not move Projects cards or edit view filters except to keep Status in sync with the label just set. Carve-out: the owner explicitly asks.
- Project Status has **no default** option. On intake, the same turn that creates the issue also adds the card if it is missing and sets Status = Очередь ([intake](../../lifecycle/01-intake.md)).

## Board hygiene (deleted / orchestrator-only)
The former board mover / hygiene script and `board-sync` workflow are **removed**. Nothing auto-moves cards, Status, columns or «Приоритет». The orchestrator alone adds missing cards, sets Status with the label, archives when needed, and orders Очередь by «Приоритет» when refreshing the queue. Call any leftover board-helper description “hygiene deleted / orchestrator-only”.

## Rules
- Exactly one `статус:*` on every open issue; a closed issue has only `статус: готово`. Close only by the [close procedure](columns/done.md), never from a PR body.
- Columns and their entry and exit rules: [columns/README.md](columns/README.md). Label spelling: [labels](../issues/labels.md).
- The Status field needs one option per column name (same spelling), including **Демо**. Status options are one shared list, and every option stays visible. The orchestrator asks the owner to create a missing option and does not set the matching label until the option exists. Until «Демо» exists, the first epic that reaches the demo stays in В работе with `Question` = `create Status «Демо»` ([memory](../memory.md#question)) and the owner is asked once to create it ([epic demo](../../lifecycle/13-epic-acceptance.md)). Status option «Аналитика» is removed; label `статус: аналитика` is deleted. Remove obsolete «На ревью» once live cards no longer use it; a card still on it is mapped by the [in-flight rule](../../lifecycle/README.md#gates). «Архитектура» stays: it is the epic column. A feature card found on it is mapped by that same rule. Removing a Status option is a project setting and waits for the owner's yes.
- Epic cards move only along Очередь → Бизнес-анализ → Архитектура → Разбиение → В работе → Демо → Готово, plus Удержание. Feature and bug-feature cards follow [the flow](../../lifecycle/README.md#flow): Тест-кейсы only when the item is Крупная and `Тесты` is `сначала сценарии`; every other feature goes from Очередь to Разработка at [take](../../lifecycle/README.md#take). An item already in Тест-кейсы when this rule set took effect stays ([in-flight](../../lifecycle/README.md#gates)). No feature column Аналитика or Архитектура ([columns](columns/README.md), [test policy](../../lifecycle/05-epic-split.md#kind-and-test-policy)). Non-product cards keep their short route ([non-product work](../../lifecycle/non-product-work.md)). The orchestrator enforces the route. All Status options stay on this one board.
- Card order: Очередь top = next by «Приоритет», then by issue number; Готово newest closed first; other columns by issue number; Удержание is its own column.
- Leftover `статус: в работе` or `статус: на ревью` on a feature: on the next touch the orchestrator maps it to the column of the work in progress by the [in-flight rule](../../lifecycle/README.md#gates).
- A body line `⏸ На удержании` has no process meaning; hold only by `статус: удержание` ([Удержание](columns/on-hold.md)). Remove the prefix when the issue is next edited.
