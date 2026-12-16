# Project: TravelAgency

## Overview
Personal pet project: a travel agency website and its backend. Visitors search and compare package tours, send a booking request, and talk to a manager in chat.
Services are .NET 10 in `src/Services`, behind a YARP gateway, with gRPC between them, PostgreSQL, Redis, and MinIO. The site is React 19, TypeScript, and Vite (`src/Frontend/travel-agency-frontend`).
Tests follow the neighbouring projects: `*.UnitTests`, `*.IntegrationTests` (Testcontainers), and vitest. Follow the neighbouring code.
One environment today: dev (Staging), basic auth, a self-signed certificate. Test and production come later; when they exist, add them here and in [deploy and acceptance](lifecycle/11-deploy-and-acceptance.md).
Addresses and credentials are not in the repo (box-only ops file held by the orchestrator). Smoke on dev is login, catalog, and booking.
A merge to `main` automatically deploys to dev («Deploy to dev»). CI checks: [CI/CD](elements/ci-cd.md).
The repo state wins over any description. [Commit](templates/github/commit.md) and [PR](templates/github/pull-request.md) templates (mirrored by `.github/pull_request_template.md`) win on format conflicts.
Roles, language, chat, files, booking, and the dev machine: [Current product facts](#current-product-facts).

## Current product facts
Facts that change with the product. Role principles do not restate them. A launch pastes [Overview](#overview) and this list.
- Roles today: guest, client, manager, administrator. The administrator passes the manager's checks, except exceptions named explicitly. New roles and rights may appear.
- The interface is Russian. There is no translation library yet. A language choice is planned (Russian, English, and others). Keep new texts so they can be extracted for translation. Do not add a translation library without a decision.
- One chat between the client and the whole agency. Telegram is the convenience reference.
- Chat attachments: up to 25 MiB, any type, quarantine and an antivirus scan. Other file kinds have their own limits.
- A booking request goes through six statuses. The product has no payments. Reviews are still a stub.
- Only the gateway is open to the outside. gRPC between services stays on an internal port.
- The dev machine has 4 GB of memory and 50 GB of disk. Antivirus uses about 1.5 GB and does not update its signature databases itself.
- Migrations apply when the containers start.

## Facts
- Repo `PlutoGr/TravelAgency` (public). Wiki: separate repo `TravelAgency.wiki.git`, branch `master`, push = publish (public).
- Board: one private GitHub Project titled «Задачи», at `PlutoGr/projects/2` ([board](elements/board/README.md)). If the live title differs, the orchestrator renames it to «Задачи».
- Team rules (secrets, merge order and the rest) live in this package, never in the wiki. Private ops facts are in `/home/box/shared/travelagency/OPS.md`.

## Standing backlog
One backlog issue for accidental bugs and tiny features that do not belong to a product epic: **#8** («мелкие доработки»). Rename and reformat that issue in the later docs-and-tasks phase. Items go there first; when taken, they may become epics on the roadmap. Children use the normal Feature / bug-feature FSM ([bugs](lifecycle/bugs.md)).

## Product themes
Coarse product focus (not the «Приоритет» field): 1. Bugs and UX. 2. Profiles. 3. Chat. 4. Aggregation. The orchestrator orders work within this; changing the theme order needs the owner. Queue numbers: [queue priority](elements/board/queue-priority.md).

## Parallel work
- A **stream** is one feature (one issue, one agent, one pull request).
- Features under one epic may run in parallel. Merge one PR at a time; per stream 1 active item and at most 1 waiting.
- Start the next item only if it touches no files, endpoints or migrations of an open PR, does not depend on an unmerged PR, and its criteria are final. Branch from fresh `main`.
- Any doubt about overlap: wait, or launch a review with the [reviewer brief](briefs/reviewer.md). After the previous merge, update the branch before review.
- Returns first (acceptance miss, review changes, new analysis for an item in flight) over new work.
- Temporary dumps on dev are allowed if deleted after the check.
