# Project Changelog

> **Retention policy:** 7 most recent milestones live in this hot file; older entries roll to [`archive/changelog-history.md`](../archive/changelog-history.md) — see [`RETENTION_RUNBOOK.md`](RETENTION_RUNBOOK.md). Maintained by the Archivist at mission close.

## [#36 / PR #45] — 2026-12-06
### Added
- `Game -> GameRound -> Song` hierarchy (`V6__rounds_and_songs_hierarchy.sql`), per-round playlists, `Absolute` vs `Relative` (1,000 top) scoring rollup, uncapped `GetRoomScoreboards` RPC, and bottom-up chunked Host scoreboard reveal.
### Changed
- Decomposed `HostView.vue` and `PlayerView.vue` into focused single-responsibility components (`HostSetupPanel`, `HostLobbyPanel`, `HostPlayingPanel`, `HostSummaryPanel`, `PlayerJoinForm`, `PlayerPlayingPanel`, `PlayerSummaryPanel`) and composables (`useHostGame`, `usePlayerGame`, `useHostAudio`, `usePlayerGuess`, `useGuestClaim`, `useScoreboards`, `useLobbyRoster`).
### Verified
- `dotnet test Musically.sln` (190/190 pass on Postgres 17), `oxlint` (0 warnings/errors), `vue-tsc --build`, `vite build`, and Vitest (`41/41` pass); PR CI 6/6 green.

## [#41] — 2026-12-06
### Added
- OpenTelemetry distributed tracing across `Musically.API` (ASP.NET Core, `HttpClient`, `Npgsql` spans) and Caddy (`traceparent` forwarding).

## [#32 / #33] — 2026-12-05
### Added
- Unique music-themed guest display name generator (`GET /api/players/suggest-name`), paginated Host lobby roster (`GetLobbyPlayersPage`), and clean reveal masking improvements.

## [#29 / #30] — 2026-12-04
### Added
- 60-second dual-target (`Title` + `Artist`) progressive reveal schedule (`BuildCombined`) with automated demo game runner (`DemoGameRunner`).

## [#26 / #27] — 2026-12-03
### Added
- `IMusicProvider` (`LocalDemoMusicProvider` HTTP `206` Range streaming + `SpotifyMusicProvider` Web Playback SDK), Admin `/api/tracks`, and `Musically.LoadTest` (20 Hosts x 2,000 Players).

## [#23 / #24 / #25] — 2026-12-02
### Added
- `.NET 11` API + `PostgreSignalR`, Logto OIDC BFF cookie auth + guest claiming, `RoomRuntimeState` engine + Damerau-Levenshtein matcher + decay scorer, Flyway `V2..V5`, and Vue 3 SPA.

## [#22] — 2026-12-01
### Added
- Repository bootstrap (`develop`/`main` GitHub rulesets), Docker Compose stack, Railway IaC (`.railway/railway.ts`), and health probes.

---

**Archive:** Older entries are in [archive/changelog-history.md](../archive/changelog-history.md). Last archive sweep: session 0.
