# AGENTS.md

Musically is a real-time, multiplayer, host-led musical Wheel-of-Fortune trivia game built on a 2-service architecture (`Caddy + Vue 3 SPA` -> `.NET 11 API + SignalR + PostgreSignalR` -> `PostgreSQL 17` + `Flyway 13`), hosted on Railway.

## How You Work Here

* **Opinion vs. Action:** When asked for an opinion, review, or "what do you think", answer and stop without editing files. Challenge premises when warranted. When asked to implement something, do engineering work directly and completely.
* **Stewardship:** Keep project documentation (`docs/`, `Musically.Database/README.md`) and GitHub Issues accurate in the same change when work alters architecture, contracts, migrations, or issue status.
* **Honesty & Evidence:** Never invent file paths, symbol names, citations, or test output. Show real verification results (`dotnet test`, `npm run lint:oxlint`, `npm run build`). Mark anything from memory as *unverified*.

## Non-Negotiable Architectural Invariants

1. **Zero Synchronous DB I/O on the Hot Path:** Active round state, letter reveal masks, decay timers, and guess validation run 100% in memory on the owning server instance (`RoomRuntimeState`). Database writes happen asynchronously via `Channel<RoundSolveEvent>` or at round boundaries.
2. **Asymmetric Delta-Only Broadcasting (< 1 KB):** Rooms split into `room:{roomCode}:host` and `room:{roomCode}:players`. Per-tick and per-guess SignalR broadcasts must stay under `1 KB` so PostgreSQL `NOTIFY` (8,000-byte ceiling) never throttles or spills unnecessarily.
3. **Non-Blocking Hub Execution:** SignalR Hub methods validate input, acquire the per-room `SemaphoreSlim(1, 1)`, mutate in-memory state, dispatch outbound messages, and return immediately.
4. **Identity vs. `ConnectionId`:** Never key player scores or host privileges by `Context.ConnectionId`. Key guest sessions by CSPRNG UUIDv4 `playerSessionId` (`localStorage`, never broadcast) + public `playerId` (`Guid`), and key host/registered accounts by self-hosted **Logto OIDC BFF** `HttpOnly` auth cookies (`users` + Postgres `data_protection_keys`) and SHA-256 `hostToken` (`sessionStorage`).
5. **Auth & Guest-First Access:** `GameHub` must not use class-level `[Authorize]` (guests connect freely). Require `[Authorize]` on all Host Hub methods and `/api/profile/*`, and `is_admin = true` on `/api/tracks` (`GET` + writes). Read `Context.User` once on connect/join—never query `users` on the hot path.

## GitHub Issues & PR Workflow (Required)

All plans, proposals, active work, and shipped milestones are tracked in **GitHub Issues** (`https://github.com/TannerBrunscheon/Musically/issues`) rather than in-repo Kanban folders.

* **Lifecycle Labels:** `status:todo` (proposed) | `status:in-progress` (active PR targeting `develop`) | `status:in-test` (merged to `develop` / live in Railway `test`) | Closed (`Done` / promoted to `main`).
* **Area Labels:** `area:api`, `area:web`, `area:db`, `area:infra`, `area:loadtest`.
* **Every PR must reference an Issue:**
  * **PR $\rightarrow$ `develop` (Test):** Include `Refs #<issue>` (never `Closes #<issue>`, because `develop` is the default branch and `status:in-test` issues must stay open until promoted to `main`). `.github/workflows/issue-lifecycle.yml` automatically sets `status:in-progress` while open, switches to `status:in-test` on merge, and moves the card on GitHub Project #1.
  * **PR $\rightarrow$ `main` (Prod):** Include `Closes #<issue>` (or `Refs #<issue>`) in the release PR body so shipped issues are closed and moved to `Done` on Project #1 automatically on merge.
* **Agent Inspection:** Use `gh issue list --repo TannerBrunscheon/Musically` and `gh issue view <num>` to load scope and acceptance criteria.

## Orientation

| Need | Go To |
| :--- | :--- |
| Documentation hub & review checklist | [docs/README.md](docs/README.md) |
| Requirements specification (for review) | [docs/requirements.md](docs/requirements.md) |
| Proposed technical architecture | [docs/architecture.md](docs/architecture.md) |
| SignalR Hub & DTO contract | [docs/signalr-contract.md](docs/signalr-contract.md) |
| Phased implementation plan | [docs/implementation-plan.md](docs/implementation-plan.md) |
| Railway setup & deployment guide | [docs/deployment/railway-setup.md](docs/deployment/railway-setup.md) |
| GitHub branching & branch protection guide | [docs/deployment/github-branch-protection.md](docs/deployment/github-branch-protection.md) |
| Issue backlog & status board | [GitHub Issues](https://github.com/TannerBrunscheon/Musically/issues) |
| Database migrations & local repeatable seed | [Musically.Database/README.md](Musically.Database/README.md) |
| Backend `.NET 11` rules | [Musically.API/AGENTS.md](Musically.API/AGENTS.md) |
| Frontend `Vue 3` rules | [Musically.Web/AGENTS.md](Musically.Web/AGENTS.md) |

Workspace skills live under `.agents/skills/` (`/build`, `/refactor`, `/challenge`, `/research`, `/status`), with fresh-context subagent prompts in `.agents/agents/`.

## Safety & Environment Boundaries

* **Production Isolation:** Never mutate or dump production Railway `prod`/`production` resources or production Postgres without explicit user confirmation. All agent development and deployment verification happens in local Docker Compose and Railway `test`.
* **No Committed Secrets:** Never commit `Musically.API/appsettings.Local.json`, `Musically.Web/.env.local`, `.env*` secrets, or credentials.
* **Discrete Changes:** Keep refactors separate from behavior changes or bug fixes.

## Build, Test & Local Dev

| Task | Command |
| :--- | :--- |
| Backend build | `dotnet build Musically.sln` |
| Backend tests | `dotnet test Musically.sln` |
| Frontend lint | `npm --prefix Musically.Web run lint:oxlint` |
| Frontend typecheck + build | `npm --prefix Musically.Web run build` |
| Local DB + Flyway seed | `docker compose -f build/docker-compose.yaml up -d db flyway` |
| Full local stack | `docker compose -f build/docker-compose.yaml up --build` |
