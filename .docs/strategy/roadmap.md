# Project Roadmap — Musically

> Live issue states and cards are tracked on **[GitHub Project #1 (Musically)](https://github.com/users/TannerBrunscheon/projects/1)** via `.agents/scripts/gh_project.py`.

## Shipped / In-Test Milestones (`develop` -> Railway `test`)
- **Cards 001–006 (`#22`–`#27`):** Solution bootstrap, Postgres/Flyway `V1–V5`, Logto OIDC BFF, `PostgreSignalR`, in-memory engine + Damerau-Levenshtein + decay scoring, Vue 3 Host/Player SPA, Local Demo & Spotify Premium providers, and `20x100` LoadTest harness.
- **Cards 012–020 (`#29`–`#41`):** 60s dual Title+Artist reveals, unique musical guest usernames, paginated Host lobby roster, automated demo runner, OpenTelemetry distributed tracing (`API` + `Caddy`).
- **Issue `#36` (PR `#45`):** `Game -> GameRound -> Song` hierarchy, per-round playlists, Relative/Absolute rollup, uncapped `GetRoomScoreboards` RPC, Host bottom-up chunked scoreboard reveal, and decomposed Vue 3 components/composables.

## Active & Upcoming Milestones
- [ ] **Issue `#43` (Card 021):** Stuck & Abandoned Room Cleanup, Host End/Abandon Action & TTL Eviction (`Todo` on Project #1).
- [ ] **Workflow Transition:** Library-First Engineering (`.docs/`, `.plans/`, `lfe-*` + `gh_project.py` Project #1 sync).
- [ ] **Card `007` (`#28`) / Production Cutover:** Railway `test` full QA sign-off and PR `develop` -> `main` closing shipped `status:in-test` issues to `Done`.
