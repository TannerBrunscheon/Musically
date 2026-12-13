# Changelog Archive

> **Hot Tier:** The 7 most recent milestones live in [`.docs/quality/CHANGELOG.md`](../quality/CHANGELOG.md).
> Older milestones are moved here by the Archivist when an 8th milestone ships, per the Retention Policy in [`.docs/protocol/GOVERNANCE.md`](../protocol/GOVERNANCE.md).

## Archived Milestones Index

| Version | Date | Headline | Archived in session |
|---|---|---|---|
| `#32 / #33` | 2026-12-05 | Unique music-themed guest display name generator (`GET /api/players/suggest-name`), paginated Host lobby roster, and clean reveal masking improvements | 5 |
| `#41` | 2026-12-06 | OpenTelemetry distributed tracing across `Musically.API` and Caddy | 7 |
| `#36 / PR #45` | 2026-12-06 | `Game -> GameRound -> Song` hierarchy, Relative scoring rollup, uncapped scoreboards, and Vue panel/composable decomposition | 8 |
| `#29 / #30` | 2026-12-04 | 60-second dual-target reveal schedule and `DemoGameRunner` | 5 |
| `#26 / #27` | 2026-12-03 | `IMusicProvider`, HTTP Range streaming, Spotify Web Playback SDK, and `Musically.LoadTest` | 5 |
| `#23 / #24 / #25` | 2026-12-02 | `.NET 11` API, `PostgreSignalR`, Logto OIDC BFF, game engine, Flyway `V2..V5`, and Vue 3 SPA | 4 |
| `#22` | 2026-12-01 | Repository bootstrap, Docker Compose stack, Railway IaC, and health probes | 1 |

---

## [#36 / PR #45] — 2026-12-06
### Added
- `Game -> GameRound -> Song` hierarchy (`V6__rounds_and_songs_hierarchy.sql`), per-round playlists, `Absolute` vs `Relative` (1,000 top) scoring rollup, uncapped `GetRoomScoreboards` RPC, and bottom-up chunked Host scoreboard reveal.
### Changed
- Decomposed `HostView.vue` and `PlayerView.vue` into focused single-responsibility components (`HostSetupPanel`, `HostLobbyPanel`, `HostPlayingPanel`, `HostSummaryPanel`, `PlayerJoinForm`, `PlayerPlayingPanel`, `PlayerSummaryPanel`) and composables (`useHostGame`, `usePlayerGame`, `useHostAudio`, `usePlayerGuess`, `useGuestClaim`, `useScoreboards`, `useLobbyRoster`).
### Verified
- `dotnet test Musically.sln` (190/190 pass on Postgres 17), `oxlint` (0 warnings/errors), `vue-tsc --build`, `vite build`, and Vitest (`41/41` pass); PR CI 6/6 green.
### Notes
- Archived from `CHANGELOG.md` on 2026-12-13 by the Archivist when `#70` Slice 5 shipped.

## [#41] — 2026-12-06
### Added
- OpenTelemetry distributed tracing across `Musically.API` (ASP.NET Core, `HttpClient`, `Npgsql` spans) and Caddy (`traceparent` forwarding).
### Notes
- Archived from `CHANGELOG.md` on 2026-12-13 by the Archivist when `#70` Slice 4 shipped.

## [#32 / #33] — 2026-12-05
### Added
- Unique music-themed guest display name generator (`GET /api/players/suggest-name`), paginated Host lobby roster (`GetLobbyPlayersPage`), and clean reveal masking improvements.
### Notes
- Archived from `CHANGELOG.md` on 2026-12-13 by the Archivist when `#70` Slice 3 shipped.

## [#29 / #30] — 2026-12-04
### Added
- 60-second dual-target (`Title` + `Artist`) progressive reveal schedule (`BuildCombined`) with automated demo game runner (`DemoGameRunner`).
### Notes
- Archived from `CHANGELOG.md` on 2026-12-13 by the Archivist when `#70` Slice 2 shipped.

## [#26 / #27] — 2026-12-03
### Added
- `IMusicProvider` (`LocalDemoMusicProvider` HTTP `206` Range streaming + `SpotifyMusicProvider` Web Playback SDK), Admin `/api/tracks`, and `Musically.LoadTest` (20 Hosts x 2,000 Players).
### Notes
- Archived from `CHANGELOG.md` on 2026-12-13 by the Archivist when `#70` Slice 1 shipped.

## [#23 / #24 / #25] — 2026-12-02
### Added
- `.NET 11` API + `PostgreSignalR`, Logto OIDC BFF cookie auth + guest claiming, `RoomRuntimeState` engine + Damerau-Levenshtein matcher + decay scorer, Flyway `V2..V5`, and Vue 3 SPA.
### Notes
- Archived from `CHANGELOG.md` on 2026-12-07 by the Archivist when `#38` shipped.

## [#22] — 2026-12-01
### Added
- Repository bootstrap (`develop`/`main` GitHub rulesets), Docker Compose stack, Railway IaC (`.railway/railway.ts`), and health probes.
### Notes
- Archived from `CHANGELOG.md` on 2026-12-07 by the Archivist when `#37` Slice 1 shipped.

<!--
Example archived entry (for LLM format guidance — the Archivist moves entries here when CHANGELOG.md exceeds 7 milestones):

## [v0.1.0] — 2026-01-15
### Added
- Initial project scaffolding and domain extraction (Day 0).
- Core entity model defined in `CONTEXT.md`.
- First ADR recorded: ADR 1 — Adopt LFE Protocol.
### Notes
- Archived from CHANGELOG.md on 2026-06-01 by the Archivist after milestone 8 shipped.
-->
