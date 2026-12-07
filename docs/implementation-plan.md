# Phased Implementation Plan

> **Issue Tracker:** [GitHub Issues (`TannerBrunscheon/Musically`)](https://github.com/TannerBrunscheon/Musically/issues)

---

## 1. Milestone Dependency Graph

```mermaid
flowchart LR
    C001["Card 001: Bootstrap, Docs & Skeletons (In Progress)"] --> C002["Card 002: Solution, DB Schema, Logto OIDC BFF & PostgreSignalR"]
    C002 --> C003["Card 003: In-Memory Room Engine & String Matcher"]
    C002 --> C005["Card 005: Track Catalog & Media Delivery"]
    C003 --> C004["Card 004: Host & Player Vue 3 Clients"]
    C005 --> C004
    C004 --> C006["Card 006: Load Test (20 Rooms / 2,000 Players)"]
    C006 --> C007["Card 007: Prod Hardening & Railway Cutover"]
```

---

## 2. Roadmap & Card Mapping

| Card | Milestone | Scope | Key Verification Gate |
| :--- | :--- | :--- | :--- |
| **[#22 (001)](https://github.com/TannerBrunscheon/Musically/issues/22)** | Bootstrap & Docs | Git branches (`develop`/`main`), `.agents/`, CI, Docker & Railway IaC (`.railway/railway.ts` + GitOps CI), walking-skeleton health probe, requirements/architecture/plan docs | `dotnet test`, `oxlint`, `npm run build`, CI `validate-config` + `dotnet` + `web`, PR `develop` -> `main` review |
| **[#23 (002)](https://github.com/TannerBrunscheon/Musically/issues/23)** | Spec Milestone 1 | `PostgreSignalR` (`ChannelRouting.Shared` + single `NpgsqlDataSource`), self-hosted Logto OIDC BFF (`AddCookie` + `AddOpenIdConnect` + Postgres `data_protection_keys` + `UseForwardedHeaders` + CSWSH `Origin` guard + `OnTokenValidated` sync), `IGameClient` + `GameHub` shell, Flyway `V2__core_game_tables.sql` (`users`, `user_music_connections`, `data_protection_keys`, `rooms`, `rounds`, `room_players`, `tracks`, `round_results` + indexes), local seed | `docker compose up --build` starts Postgres + Flyway + API + Caddy; `/api/auth/login` -> Logto -> `/api/auth/callback` sets `HttpOnly` cookie and SignalR relays group messages |
| **[#24 (003)](https://github.com/TannerBrunscheon/Musically/issues/24)** | Spec Milestone 2 | `RoomRuntimeState` + `SemaphoreSlim(1,1)`, `RoomTickHostedService` (`PeriodicTimer` 250ms), crash-recovery reconstruction + catch-up reveals, `RoundPaused`/`RoundResumed`/`ResumePlayback`, metadata sanitizer (`\b` bounded), weighted reveal scheduler (`0–9`, backward-drift dedupe), Damerau-Levenshtein matcher (`min(dist, distWithoutThe)`) + 1s cooldown, clamped decay scoring, `Channel<RoundSolveEvent>` async batch writer (`ON CONFLICT DO NOTHING` + authoritative `total_score`) | Extensive `xUnit` suite covering sanitizer regex, reveal windows, distance thresholds, decay floor/ceiling, concurrency, pause/resume & batch persistence |
| **[#25 (004)](https://github.com/TannerBrunscheon/Musically/issues/25)** | Spec Milestone 3 | Vue 3 `useAuthStore` (`/api/auth/{login,logout,me}` — zero frontend auth SDK; Logto hosts Email/Password, OAuth & Passkeys), `@microsoft/signalr` (`skipNegotiation: true`, WebSockets, same-origin `HttpOnly` cookie), Host screen (login gate, `IHostAudioPlayer` for `Html5AudioPlayer` + `SpotifyWebPlaybackPlayer`, playlist picker, autoplay unlock & post-refresh resume button, 2s heartbeat, live solve feed), Player screen (guest-first join with UUIDv4 session, optional sign-in & claim guest session, Profile stats page, masked board, cooldown UI, pause banner, reconnect resync) | `oxlint` + `vue-tsc` + `vite build`, local end-to-end game play over Caddy `/hubs/*` WebSocket proxy on desktop + mobile Safari |
| **[#26 (005)](https://github.com/TannerBrunscheon/Musically/issues/26)** | Music Providers | Pluggable `IMusicProvider` (`LocalDemoMusicProvider` HTTP Range `/media/*` demo MP3s + `SpotifyMusicProvider` Host Premium OAuth/playlists/tokens + extensible seam), Admin (`is_admin`) `/api/tracks` (`GET` + writes), metadata clean preview | Demo tracks stream cleanly via HTTP `206`; Spotify Premium Hosts select & play playlists; catalog reads & writes reject non-admin callers (`403`) |
| **[#27 (006)](https://github.com/TannerBrunscheon/Musically/issues/27)** | Spec Milestone 4 | `Musically.LoadTest` console harness spinning up **20 Hosts + 2,000 Players** submitting burst guesses against v1 `numReplicas = 1` + crash/restart state reconstruction test | Zero thread-pool starvation, `< 100 ms` p95 guess latency, `< 1 KB` per-tick/per-guess (`< 4 KB` Top-15 `RoundEnded`), `< 5 s` crash recovery |
| **[#28 (007)](https://github.com/TannerBrunscheon/Musically/issues/28)** | Launch & Ops | Rate limiting, stale room TTL cleanup, structured logs & metrics, Railway `test` full QA sign-off, user-controlled `production` cutover | Railway `test` QA sign-off checklist passed; `develop` -> `main` promotion |

---

## 3. Definition of Done (Every Issue)

1. All acceptance criteria implemented with zero warnings (`<TreatWarningsAsErrors>True</TreatWarningsAsErrors>`, `oxlint`).
2. Unit/integration tests added in `Musically.Tests` and passing via `dotnet test Musically.sln`.
3. `npm --prefix Musically.Web run lint:oxlint && npm --prefix Musically.Web run build` passes cleanly.
4. Any new SQL schema change lives in a backward-compatible `Musically.Database/migrations/V<N>__<slug>.sql` and runs cleanly via Flyway.
5. PR references the target GitHub Issue (`Refs #<issue>` for `develop` → `status:in-test`; `Closes #<issue>` on `main` promotion).
