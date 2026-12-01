# Phased Implementation Plan

> **Status:** Proposed for Review (`Card 001`)  
> **Kanban Board:** [docs/kanban/README.md](kanban/README.md)

---

## 1. Milestone Dependency Graph

```mermaid
flowchart LR
    C001["Card 001: Bootstrap, Docs & Skeletons (In Progress)"] --> C002["Card 002: Solution, DB Schema & PostgreSignalR"]
    C002 --> C003["Card 003: In-Memory Room Engine & String Matcher"]
    C002 --> C005["Card 005: Track Catalog & Media Delivery"]
    C002 --> C008["Card 008: OAuth (Google) & Passkeys (WebAuthn)"]
    C003 --> C004["Card 004: Host & Player Vue 3 Clients"]
    C005 --> C004
    C008 --> C004
    C004 --> C006["Card 006: Load Test (20 Rooms / 2,000 Players)"]
    C006 --> C007["Card 007: Prod Hardening & Railway Cutover"]
```

---

## 2. Roadmap & Card Mapping

| Card | Milestone | Scope | Key Verification Gate |
| :--- | :--- | :--- | :--- |
| **[001](kanban/in-progress/001-repo-bootstrap-and-architecture-docs/README.md)** | Bootstrap & Docs | Git branches (`develop`/`main`), `.agents/`, CI, Docker/Railway manifests, walking-skeleton health probe, requirements/architecture/plan docs | `dotnet test`, `oxlint`, `npm run build`, CI `validate-config` + `dotnet` + `web`, PR `develop` -> `main` review |
| **[002](kanban/todo/002-solution-scaffold-and-signalr-backplane/README.md)** | Spec Milestone 1 | `PostgreSignalR` (`ChannelRouting.Shared` + payload table), self-hosted `.NET 10` Cookie Auth (`HttpOnly`/`SameSite=Lax` + Argon2id hashing + Postgres `data_protection_keys` + `UseForwardedHeaders`), `IGameClient` + `GameHub` shell, Flyway `V2__core_game_tables.sql` (`users`, `user_external_logins`, `user_passkeys`, `webauthn_challenges`, `data_protection_keys`, `rooms`, `rounds`, `room_players`, `tracks`, `round_results`), local seed | `docker compose up --build` starts Postgres + Flyway + API + Caddy; `/api/auth/register` & `/api/auth/login` set cookie across replicas and SignalR relays group messages |
| **[003](kanban/todo/003-in-memory-room-engine-and-string-matcher/README.md)** | Spec Milestone 2 | `RoomRuntimeState` + `SemaphoreSlim(1,1)`, `RoomTickHostedService` (`PeriodicTimer` 250ms), single-owner replica heartbeat/failover, metadata sanitizer, weighted reveal scheduler, Damerau-Levenshtein matcher + 1s cooldown, decay scoring, `Channel<RoundSolveEvent>` async batch writer | Extensive `xUnit` suite covering sanitizer regex, reveal windows, distance thresholds, decay floor/ceiling, concurrency & batch persistence |
| **[004](kanban/todo/004-host-and-player-web-clients/README.md)** | Spec Milestone 3 | Vue 3 `useAuthStore` + Login/Register UI (integrating Card `008` OAuth & Passkeys), `@microsoft/signalr` (`skipNegotiation: true`, WebSockets, same-origin `HttpOnly` cookie), Host screen (login gate, `<audio>`, autoplay unlock, heartbeat, live solve feed), Player screen (guest-first join, optional sign-in & claim guest session, Profile stats page, masked board, cooldown UI, reconnect resync) | `oxlint` + `vue-tsc` + `vite build`, local end-to-end game play over Caddy `/hubs/*` WebSocket proxy on desktop + mobile Safari |
| **[005](kanban/todo/005-track-catalog-and-media-delivery/README.md)** | Media & Catalog | PoC static MP3 serving with HTTP Range (`EnableRangeProcessing: true`), sample public-domain/test tracks, Admin (`is_admin`) track catalog endpoints, metadata clean preview, Cloudflare R2 / S3 storage adapter | Host `<audio>` seeks cleanly across HTTP Range requests; catalog writes reject non-admin callers (`403`) |
| **[006](kanban/todo/006-load-testing-and-multi-replica-verification/README.md)** | Spec Milestone 4 | `Musically.LoadTest` console harness spinning up **20 Hosts + 2,000 Players** submitting burst guesses + multi-replica failover test | Zero thread-pool starvation, `< 100 ms` p95 guess latency, `< 1 KB` broadcast payloads, `< 5 s` replica failover |
| **[007](kanban/todo/007-production-hardening-and-railway-cutover/README.md)** | Launch & Ops | Rate limiting, stale room TTL cleanup, structured logs & metrics, Railway `test` full QA sign-off, user-controlled `production` cutover | Railway `test` QA sign-off checklist passed; `develop` -> `main` promotion |
| **[008](kanban/todo/008-oauth-and-passkeys-auth/README.md)** | Auth Upgrade | Google OAuth (`user_external_logins` + verified-email linking) and Passkeys / WebAuthn (`Fido2NetLib` + `user_passkeys` + atomic `webauthn_challenges` + `@simplewebauthn/browser` on `/login` & `/profile`) | `dotnet test` verifies OAuth verified-email linking & challenge replay rejection; Passkey & Google sign-in issue `musically.auth` across replicas |

---

## 3. Definition of Done (Every Card)

1. All acceptance criteria implemented with zero warnings (`<TreatWarningsAsErrors>True</TreatWarningsAsErrors>`, `oxlint`).
2. Unit/integration tests added in `Musically.Tests` and passing via `dotnet test Musically.sln`.
3. `npm --prefix Musically.Web run lint:oxlint && npm --prefix Musically.Web run build` passes cleanly.
4. Any new SQL schema change lives in a backward-compatible `Musically.Database/migrations/V<N>__<slug>.sql` and runs cleanly via Flyway.
5. Kanban card moved per workflow rules (`todo/` -> `in-progress/` for `develop`; `in-progress/` -> `done/` for `main`) and [docs/kanban/README.md](kanban/README.md) updated.
