---
name: build
description: >-
  Implement a Musically proposal or feature increment — plan against acceptance criteria,
  write Flyway migrations, .NET 10 API/SignalR services, xUnit tests, and Vue 3 UI together,
  and verify builds before opening a PR. Use when implementing a feature or card in docs/kanban/.
---

# Build

Code, tests, and documentation move together. An increment is not done until `dotnet test Musically.sln` and `npm --prefix Musically.Web run lint:oxlint && npm --prefix Musically.Web run build` pass cleanly.

## Workflow

1. **Load context:** Read the relevant card in `docs/kanban/todo/` or `docs/kanban/in-progress/`, `AGENTS.md`, `docs/architecture.md`, `docs/signalr-contract.md`, `Musically.API/AGENTS.md`, and `Musically.Web/AGENTS.md`. Inspect existing hubs, services, SQL migrations (`Musically.Database/migrations/`), and Vue components before designing changes.
2. **Plan:** Map each acceptance criterion to the database migration (`V<N>__<slug>.sql`), API/SignalR services, xUnit tests (`Musically.Tests`), and Vue components (`Musically.Web`). Split non-trivial work into discrete, reviewable increments.
3. **Implement:**
   * **Database:** Ensure Flyway migrations are backward-compatible (`IF NOT EXISTS`, safe defaults). Never put `DELETE` / seed data in `migrations/`.
   * **Backend:** Enforce zero synchronous DB I/O on the hot path, per-room `SemaphoreSlim(1, 1)` isolation, `< 1 KB` delta SignalR payloads (`ChannelRouting.Shared`), and pure testable logic (sanitizers, reveal schedulers, Damerau-Levenshtein matcher, decay scorer) with xUnit tests.
   * **Frontend:** Pin SignalR clients to `skipNegotiation: true` + `HttpTransportType.WebSockets`, persist `playerSessionId` in `localStorage` and `hostToken` in `sessionStorage`, and keep mobile/desktop views responsive.
4. **Verify:**
   * `dotnet test Musically.sln`
   * `npm --prefix Musically.Web run lint:oxlint && npm --prefix Musically.Web run build`
   * If a Flyway migration was added: `docker compose -f build/docker-compose.yaml up --build --force-recreate -d flyway` and confirm it migrates cleanly.
5. **Move Kanban card & report:** Move the card (`todo/` $\rightarrow$ `in-progress/` for PRs to `develop`, or `in-progress/` $\rightarrow$ `done/` for PRs to `main`), update `docs/kanban/README.md` + card checkboxes, and report the exact verification outputs.

## Gotchas

* Keep mechanical refactors separate from behavior changes (`/refactor`).
* Never commit `appsettings.Local.json` or `.env.local`.
