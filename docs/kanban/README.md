# Musically Kanban Board

All project plans, proposals, active work, and shipped milestones live under `docs/kanban/` as numbered card folders (`<NNN>-<slug>/`).

## Structure
- **`todo/`** — Proposed milestones & features not yet started on `develop`
- **`in-progress/`** — Work merged/targeted to `develop` (Test) that has not yet been promoted to `main` (Prod)
- **`done/`** — Completed work promoted to `main` (Prod)

Each card is a numbered folder containing a `README.md` plus any supporting notes.

## Card Movement Rules (Required on Every PR)
Every Pull Request **must** include a card movement in `docs/kanban/`:
1. **PR $\rightarrow$ `develop` (Test):** Move the card from `docs/kanban/todo/` to `docs/kanban/in-progress/` (or create a new numbered card directly in `docs/kanban/in-progress/`).
2. **PR $\rightarrow$ `main` (Prod):** Move the released card(s) from `docs/kanban/in-progress/` to `docs/kanban/done/`.

---

## Current Board

### Done (`main` / Prod)
*(Empty — `main` is awaiting initial PR promotion of Card `001`.)*

### In Progress (`develop` / Test)
| # | Card | Summary |
| :--- | :--- | :--- |
| `001` | [Repository Bootstrap, Docs & Walking Skeleton](in-progress/001-repo-bootstrap-and-architecture-docs/README.md) | `develop`/`main` branches, `.agents/`, CI, Docker/Railway manifests, requirements/architecture/plan docs, and basic `.NET`/`Postgres`/`Vue` skeletons |

### Todo (Proposed)
| # | Card | Summary |
| :--- | :--- | :--- |
| `002` | [Core Solution, DB Schema & PostgreSignalR Backplane](todo/002-solution-scaffold-and-signalr-backplane/README.md) | **Milestone 1:** `GameHub` + `IGameClient`, self-hosted Cookie Auth + Postgres Data Protection, `PostgreSignalR` (`ChannelRouting.Shared`), Flyway `V2__core_game_tables.sql` |
| `003` | [In-Memory Room Engine & String Matcher](todo/003-in-memory-room-engine-and-string-matcher/README.md) | **Milestone 2:** `RoomRuntimeState`, `SemaphoreSlim(1,1)`, `RoomTickHostedService`, single-owner failover, title sanitizer, reveal scheduler, Damerau-Levenshtein & decay scorer, `Channel<RoundSolveEvent>` persistence |
| `004` | [Host & Player Web Clients](todo/004-host-and-player-web-clients/README.md) | **Milestone 3:** Vue 3 Login/Register + `useAuthStore`, Host (login gate, `<audio>`, heartbeat, live feed) & Player (guest-first + optional profile/stats/claim, masked board, cooldown, reconnect resync) |
| `005` | [Track Catalog & Media Delivery](todo/005-track-catalog-and-media-delivery/README.md) | PoC HTTP Range static MP3 streaming, Admin (`is_admin`) track catalog management, and Cloudflare R2 / S3 storage adapter |
| `006` | [Load Testing & Multi-Replica Verification](todo/006-load-testing-and-multi-replica-verification/README.md) | **Milestone 4:** `Musically.LoadTest` simulating 20 Hosts + 2,000 Players (`< 100 ms` guess latency, `< 1 KB` payloads, `< 5 s` replica failover) |
| `007` | [Production Hardening & Railway Cutover](todo/007-production-hardening-and-railway-cutover/README.md) | Rate limiting, room TTL eviction, observability, Railway `test` QA sign-off, and `production` launch |
| `008` | [OAuth (Google) & Passkeys (WebAuthn)](todo/008-oauth-and-passkeys-auth/README.md) | Google OAuth (`user_external_logins`), Passkeys (`Fido2NetLib`, `user_passkeys`, atomic `webauthn_challenges`), and Vue 3 `/login` + `/profile` integration |
