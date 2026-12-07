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
| `001` | [Repository Bootstrap, Docs & Walking Skeleton](in-progress/001-repo-bootstrap-and-architecture-docs/README.md) | `develop`/`main` branches, `.agents/`, CI, Docker & Railway IaC (`.railway/railway.ts`), requirements/architecture/plan docs, and basic `.NET`/`Postgres`/`Vue` skeletons |
| `002` | [Core Solution, DB Schema & PostgreSignalR Backplane](in-progress/002-solution-scaffold-and-signalr-backplane/README.md) | **Milestone 1:** `GameHub` + `IGameClient`, self-hosted Logto OIDC BFF (`HttpOnly` cookie + Postgres `data_protection_keys` + `UseForwardedHeaders` + CSWSH guard), `PostgreSignalR` (`ChannelRouting.Shared`), Flyway `V2__core_game_tables.sql` |
| `003` | [In-Memory Room Engine & String Matcher](in-progress/003-in-memory-room-engine-and-string-matcher/README.md) | **Milestone 2:** `RoomRuntimeState`, `SemaphoreSlim(1,1)`, `RoomTickHostedService`, crash recovery, `RoundPaused`/`ResumePlayback`, title sanitizer, reveal scheduler, Damerau-Levenshtein & clamped decay scorer, `Channel<RoundSolveEvent>` (`ON CONFLICT DO NOTHING`) |
| `004` | [Host & Player Web Clients](in-progress/004-host-and-player-web-clients/README.md) | **Milestone 3:** Vue 3 `useAuthStore` (`/api/auth/*`, zero Vue auth SDK), Host (login gate, `<audio>`, post-refresh resume, 2s heartbeat, live feed) & Player (guest-first UUIDv4 + optional Logto profile/stats/claim, masked board, cooldown, reconnect resync) |
| `005` | [Pluggable Music Providers (Demo Seeds & Native Spotify)](in-progress/005-track-catalog-and-media-delivery/README.md) | `IMusicProvider` abstraction (`local` royalty-free demo MP3 pack + native `spotify` Host Premium OAuth/playlists), Admin (`is_admin`) `/api/tracks`, and extensible provider seam |
| `008` | [Bootstrap Railway `test` Environment](in-progress/008-bootstrap-railway-test-environment/README.md) | Add `FLYWAY_CONNECT_RETRIES=10` and trigger `plan-test` / `apply-test` GitOps provisioning for `test` |
| `009` | [Live Smoke Suite & Logto PAR Auth Fix](in-progress/009-live-smoke-and-test-walkthrough/README.md) | Disable `.NET` OIDC PAR (`PushedAuthorizationBehavior.Disable`) for Logto compatibility, add automated `scripts/smoke-test.mjs`, and document full QA walkthrough |
| `010` | [Automated Compose & Post-Deploy Smoke + README Badges](in-progress/010-ci-compose-and-post-deploy-smoke/README.md) | Expose `commitSha` on `/api/health`, run `compose-smoke` on PRs, auto-run post-deploy smoke on `develop` merges, and add live status badges to `README.md` |
| `011` | [Browser Audio Unlock & MPEG-1 MP3 Compatibility](in-progress/011-html5-audio-firefox-compat/README.md) | Replace 0-sample silent WAV unlock probe with 44.1 kHz 10 ms PCM WAV and encode bundled demo MP3s at standard 44.1 kHz MPEG-1 Layer III |
| `012` | [60s Rounds, Start-From-Beginning & Dual Title/Artist Bag](in-progress/012-60s-rounds-and-dual-title-artist-guess/README.md) | Play from `0 ms` for `60,000 ms` rounds, re-encode 62s demo MP3s, pool Title + Artist letters into one reveal bag, and require separate Title + Artist guesses in any order (`V4` schema) |
| `006` | [Load Testing & Crash Recovery Verification](in-progress/006-load-testing-and-multi-replica-verification/README.md) | **Milestone 4:** `Musically.LoadTest` harness (`20×100 = 2,020` WS, instantaneous `--burst-window-ms 0` guess storms, `<1s` API `SIGKILL` recovery, manual GH workflows & PC script) |
| `013` | [Automated Demo Game Runner & Realistic Bot Crowd](in-progress/013-automated-demo-game/README.md) | `--mode demo-game` & `scripts/demo-game.sh` supporting automated Host + 15 tiered bots and zero-cookie Crowd Bots for browser-hosted rooms |
| `014` | [Paginated Auto-Scroll Lobby & Clean Reveal Screen](in-progress/014-paginated-lobby-and-clean-reveal-screen/README.md) | Auto-scrolling paginated all-player roster in pre-round lobby (removing Top-15 cap) and clean Reveal-only active play screen (drop Standings & Solve Feed) |
| `018` | [Unique Usernames & Music Guest Name Generator](in-progress/018-unique-usernames-and-music-guest-names/README.md) | Case-insensitive globally unique `users.display_name` + per-room uniqueness, fun random music-themed guest usernames, and seamless end-of-game guest sign-up stat claim |
| `020` | [OpenTelemetry Distributed Tracing on Railway (`test`)](in-progress/020-otel-distributed-tracing/README.md) | Instrument `.NET 11` `API` (ASP.NET Core, `HttpClient`, `Npgsql`) and `Caddy` `Web` reverse proxy to export OTLP traces to Railway with full W3C trace propagation |

### Todo (Proposed)
| # | Card | Summary |
| :--- | :--- | :--- |
| `007` | [Production Hardening & Railway Cutover](todo/007-production-hardening-and-railway-cutover/README.md) | Rate limiting, room TTL eviction, observability, Railway `test` QA sign-off, and `production` launch |
| `015` | [Game -> Rounds -> Songs & Chunked Dual Scoreboards](todo/015-rounds-songs-hierarchy-and-chunked-scoreboards/README.md) | Split Game into Rounds (each Round can use a different playlist) and Songs; show two separate scoreboards (current vs overall) with bottom-up chunks of 5 and top-5 one-by-one reveal |
| `016` | [Host Admin Console, Queue Editor & Stage Split](todo/016-host-admin-console-queue-and-stage-split/README.md) | Base `/host` page as private Host Admin Console (audio + speaker selector, song monitor, all players/scores, round-level +/- points, kick player, search/swap & click-drag queue) + tokenized read-only Stage/Leaderboard page |
| `017` | [Room & Round Options Panel](todo/017-room-and-round-options-panel/README.md) | Room & Round Options in setup and Admin Console (`Absolute` default vs `Relative` normalized scoring locked once started; live-editable Auto-Advance, upcoming round playlists/counts, scoreboard pacing) |
| `019` | [Mobile-First Player Experience Optimization Pass](todo/019-mobile-player-experience-optimization/README.md) | Post-interface polish pass optimizing `/play` & `/play/:roomCode` heavily for mobile: soft-keyboard sticky guess dock, `16px+` no-zoom inputs, fluid `RevealBoard`, compact sticky room header, safe areas, `>=44px` touch targets, and background-resume resync |
