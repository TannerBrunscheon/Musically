# HTTP Endpoints & Key DTOs

## HTTP Endpoints (`Musically.API`)
All mutating cookie-authenticated `/api/*` endpoints verify `Origin` / `X-Requested-With: fetch` CSRF headers. Unauthenticated `/api/*` calls return `401` JSON (never HTML redirects).

| Method & Route | Auth | Purpose |
| :--- | :--- | :--- |
| `GET /health`, `GET /api/health` | Anonymous | Container liveness + PostgreSQL connectivity probe (`503` when DB unavailable). |
| `GET /api/auth/login` | Anonymous | Validates local-only `returnUrl` (`/` prefix, not `//`) and starts Logto OIDC PKCE flow. |
| `GET /api/auth/callback`, `signout-callback` | OIDC Callback | Exchanges auth code, syncs `users`, sets/clears `HttpOnly` `musically.auth` cookie. |
| `POST /api/auth/logout` | Auth + CSRF | Clears `musically.auth` cookie and initiates Logto sign-out. |
| `GET /api/auth/me` | Optional Auth | Returns `{ authenticated: false }` or `{ authenticated: true, userId, displayName, avatarUrl, isAdmin }`. |
| `GET /api/profile/me`, `PATCH /api/profile/me` | Auth Cookie | Reads profile or updates `display_name`. |
| `GET /api/profile/me/stats` | Auth Cookie | Lifetime games played, rounds solved, total points, average solve time. |
| `GET /api/profile/me/trophies` | Auth Cookie | Lists `Season Champion` trophies earned individually or as an active winning Team roster member at season close (`#122`). |
| `POST /api/profile/claim-guest` | Auth + CSRF | Rate-limited; links unclaimed guest `playerSessionId` rows + active room state to user. |
| `GET /api/leagues/{slug}/seasons/overview` | Anonymous | Returns `seasonsEnabled`, default Season Rules, open season detail, season list, and defending champions (`#122`). |
| `GET /api/leagues/{slug}/seasons`, `GET /{seasonId}` | Anonymous | Lists seasons or fetches full season detail (standings, roster, matches including voided). |
| `PUT /api/leagues/{slug}/seasons/default-rules` | League Admin + CSRF | Updates League default `SeasonRulesDto`. |
| `POST /api/leagues/{slug}/seasons` | League Admin + CSRF | Creates a new season (at most one non-archived season per League; optional Season 1 backfill). |
| `PATCH /api/leagues/{slug}/seasons/{seasonId}/rules` | League Admin + CSRF | Updates season metadata/rules while unlocked (`rules_locked_at_utc IS NULL`). |
| `POST /api/leagues/{slug}/seasons/{seasonId}/activate`, `archive` | League Admin + CSRF | Activates a `RegistrationOpen` season or atomically archives and awards `season_champions`. |
| `POST /api/leagues/{slug}/seasons/{seasonId}/register` | Auth + CSRF | Registers the caller or their Team for an open season (`FreshRegistration`). |
| `POST /api/leagues/{slug}/matches/{roomCode}/void`, `restore` | League Admin + CSRF | Reversibly voids/restores a match from Season Standings and rolling `Regular` window (`rooms` / `room_events` untouched). |
| `GET /api/players/suggest-name` | Anonymous | Generates non-colliding music-themed guest display name. |
| `GET /api/rooms/{roomCode}/replay` | Anonymous (`Finished` only) | Returns public-safe Game Tape Replay timeline from `room_events` once `RoomStatus.Finished` (`409`/`404` while active; omits `playerSessionId` & `playbackUri`). |
| `GET /media/{trackId}` | Anonymous | Range-enabled demo MP3 streaming (`EnableRangeProcessing: true`). |
| `GET /api/music/providers` | Auth Cookie | Lists `IMusicProvider` adapters (`local`, `spotify`) and link status. |
| `GET /api/music/spotify/connect`, `callback`, `DELETE disconnect` | Auth (+ CSRF on DELETE) | OAuth links encrypted Spotify Premium refresh token (`127.0.0.1` loopback in local dev). |
| `GET /api/music/spotify/token`, `playlists` | Auth Cookie | Short-lived Host Web Playback token & playlists (never sent to Players). |
| `GET/POST /api/tracks` | Auth + `is_admin` | Admin track catalog management (`403` for non-admins). |

## Core Status Enums
- **`RoomStatus`:** `Lobby (0)`, `Buffering (1)`, `Playing (2)`, `Paused (3)`, `RoundSummary (4)`, `Finished (5)`, `SongSummary (6)`
- **`ScoringMode`:** `Absolute (0)`, `Relative (1)`
- **`SummaryKind`:** `Song (0)`, `Round (1)`, `Game (2)`
- **`RevealTarget`:** `Title (0)`, `Artist (1)`

## Security Red Lines
- `HostPlaybackProvider`, `HostPlaybackUri`, and `HostStartOffsetMs` in `FullStateSync` are populated **only** for Hosts (`null` for Players).
- `PlayerSummaryDto.PlayerId` carries public `playerId` (`Guid`), never secret `playerSessionId`.
