# Project Roadmap — Musically

> Live issue states and cards are tracked on the **[GitHub Issue Board (Musically)](https://github.com/TannerBrunscheon/Musically/issues)** via `.agents/scripts/gh_project.py`.

## Shipped / In-Test Milestones (`develop` -> Railway `test`)
- **Cards 001–006 (`#22`–`#27`):** Solution bootstrap, Postgres/Flyway `V1–V5`, Logto OIDC BFF, `PostgreSignalR`, in-memory engine + Damerau-Levenshtein + decay scoring, Vue 3 Host/Player SPA, Local Demo & Spotify Premium providers, and `20x100` LoadTest harness.
- **Cards 012–020 (`#29`–`#41`):** 60s dual Title+Artist reveals, unique musical guest usernames, paginated Host lobby roster, automated demo runner, OpenTelemetry distributed tracing (`API` + `Caddy`).
- **Issue `#36` (PR `#45`):** `Game -> GameRound -> Song` hierarchy, per-round playlists, Relative/Absolute rollup, uncapped `GetRoomScoreboards` RPC, Host bottom-up chunked scoreboard reveal, and decomposed Vue 3 components/composables.
- **Issue `#37` (Card 016):** Separate Host Admin Console (`/host`), read-only silent Stage Display (`/stage`), within-round Song Queue Editor (`SetRoundSongCount`, `ShuffleRoundQueue`), live score moderation (`-`/`+`) & persistent kick blocklist, Host `Reveal All`, and Stage-to-Host `NotifyStageRevealCompleted` Auto-Advance signaling.
- **Issue `#38` (Card 017):** Room & Round Options Panel (`RoomOptionsDto`, `V10` persistence, Lobby ScoringMode lock, End Song Early, Stage Reveal Speed presets, dedicated `Settings` tab with draft Save bar & relocated Speaker controls).

## Active & Upcoming Milestones
- [ ] **Issue `#48` (Card 019):** Dynamic Live Game Round Controls (add/remove future rounds mid-game) (`Todo`).
- [ ] **Issue `#49` (Card 020):** Passive Receiver Stage Display & Host/Server-Driven Reveal State (`Todo`).
- [ ] **Issue `#43` (Card 021):** Stuck & Abandoned Room Cleanup, Host End/Abandon Action & TTL Eviction (`Todo`).
- [ ] **Issue `#40`:** Mobile-First Player Experience Optimization Pass (`Todo`).
- [ ] **Card `007` (`#28`) / Production Cutover:** Railway `test` full QA sign-off and PR `develop` -> `main` closing shipped `status:in-test` issues to `Done`.
