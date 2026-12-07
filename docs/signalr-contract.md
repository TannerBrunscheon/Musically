# Strongly-Typed SignalR & HTTP Contract

> **Status:** Proposed for Review (`Card 001`)  
> **Target Hub Route:** `/hubs/game`

---

## 1. SignalR Connection & Transport Rules

Clients **must** pin directly to WebSockets to guarantee sticky routing through Railway's edge proxy without HTTP negotiate failures. Because Caddy serves `Musically.Web` and proxies `/hubs/game` on the **same origin**, the browser automatically attaches the `HttpOnly` Logto OIDC BFF cookie (`musically.auth`) on the WebSocket upgrade handshake when signed in—and connects as a guest when signed out (zero browser JWTs or `?access_token=` query strings):

```typescript
import { HubConnectionBuilder, HttpTransportType, LogLevel } from '@microsoft/signalr';

const connection = new HubConnectionBuilder()
  .withUrl('/hubs/game', {
    skipNegotiation: true,
    transport: HttpTransportType.WebSockets,
  })
  .withAutomaticReconnect([0, 1000, 2000, 5000, 10000])
  .configureLogging(LogLevel.Information)
  .build();
```

* **Cookie Refresh on Sign-In:** If a player signs in via `/api/auth/login` or signs out via `/api/auth/logout`, the page reload or restarted `HubConnection` picks up the updated `HttpOnly` auth cookie cleanly.
* **`onreconnected` Resync:** Immediately invoke `JoinRoomAsPlayer(roomCode, playerSessionId, displayName)` or `JoinRoomAsHost(roomCode, hostToken)`. The server re-adds the new `ConnectionId` to the appropriate SignalR group and sends `FullStateSync`.

---

## 2. Group Topology & Payload Discipline

| Target | Members | Purpose | Payload Ceiling |
| :--- | :--- | :--- | :--- |
| `room:{roomCode}:host` | Authenticated Host connection(s) | Rich telemetry (`LoadTrack`, `PlayerSolvedNotification`, `RoomRosterUpdated` Top 15, round lifecycle) | `< 1 KB` per guess / tick (`< 4 KB` Top 15) |
| `room:{roomCode}:players` | All active Player connections in room | Delta-only board events (`RoundStarted`, `RevealCharacters`, `RoundPaused`, `RoundResumed`, `RoundEnded` Top 15) | `< 1 KB` per tick (`< 4 KB` Top 15 `RoundEnded`) |
| `Clients.Caller` | Requesting local connection | Private feedback (`GuessAccepted`, `GuessRejected`, `FullStateSync`) — delivered directly without traversing `PostgreSignalR` | — |

---

## 3. Server-to-Client Contract (`IGameClient`)

```csharp
public interface IGameClient
{
    // Host-only commands
    Task LoadTrack(Guid roundId, string providerType, string playbackUri, int startOffsetMs, int durationMs);
    Task PlayerSolvedNotification(Guid playerId, string displayName, string target, int pointsAwarded, int totalScore, int solveTimeMs, bool fullySolved);
    Task RoomRosterUpdated(int activePlayerCount, IReadOnlyList<PlayerSummaryDto> topPlayers); // Capped to Top 15

    // Shared Host + Player delta events
    Task RoundStarted(Guid roundId, int roundNumber, int totalRounds, string initialTitleMask, string initialArtistMask, int durationMs);
    Task SongContextUpdated(SongContextDto context);
    Task RevealCharacters(Guid roundId, IReadOnlyList<CharRevealDto> reveals);
    Task RoundPaused(Guid roundId, int elapsedMs);
    Task RoundResumed(Guid roundId, int elapsedMs);
    Task RoundEnded(Guid roundId, string title, string artist, string? albumArtUrl, IReadOnlyList<PlayerSummaryDto> leaderboard); // Capped to Top 15
    Task StageSummaryUpdated(SummaryDetailsDto summary); // Dual preview capped <= 8 per board (< 4 KB)
    Task GameEnded(int totalRounds, IReadOnlyList<PlayerSummaryDto> finalLeaderboard); // Capped to Top 15

    // Caller-specific responses
    Task GuessAccepted(Guid roundId, string target, int pointsAwarded, int totalScore, int rankInRound, bool fullySolved);
    Task GuessRejected(Guid roundId, string reason, int cooldownMs);
    Task FullStateSync(RoomSyncSnapshotDto snapshot);
}
```

### Proposed DTO Records

```csharp
public enum RoomStatus
{
    Lobby = 0,
    Buffering = 1,
    Playing = 2,
    Paused = 3,
    RoundSummary = 4,
    Finished = 5,
    SongSummary = 6
}

public enum ScoringMode
{
    Absolute = 0,
    Relative = 1
}

public enum SummaryKind
{
    Song = 0,
    Round = 1,
    Game = 2
}

public enum RevealTarget
{
    Title = 0,
    Artist = 1
}

public sealed record CharRevealDto(int Index, char Char, RevealTarget Target = RevealTarget.Title);

public sealed record PlayerSummaryDto(Guid PlayerId, string DisplayName, int TotalScore, int? LastRoundPoints, bool IsRegistered);

public sealed record CreateRoomResultDto(string RoomCode, string HostToken);

public sealed record RoomSyncSnapshotDto(
    string RoomCode,
    RoomStatus Status,
    int RoundNumber,
    int TotalRounds,
    Guid? CurrentRoundId,
    string? CurrentTitleMask,
    string? CurrentArtistMask,
    int ElapsedMs,
    int DurationMs,
    bool HasSolvedTitle,
    bool HasSolvedArtist,
    int CallerTotalScore,
    string? HostPlaybackProvider,
    string? HostPlaybackUri,
    int? HostStartOffsetMs,
    int? HostLastKnownAudioOffsetMs,
    IReadOnlyList<PlayerSummaryDto> TopPlayers);
```

> **Security Notes:**
> * `HostPlaybackProvider`, `HostPlaybackUri`, and `HostStartOffsetMs` are only populated when `FullStateSync` is sent to an authenticated Host; they are always `null` for Players.
> * `PlayerId` is the server-assigned `public_player_id` (`Guid`). Secret `playerSessionId` values are **never** broadcast to other players or Hosts.

---

## 4. Client-to-Server Contract (`GameHub`)

> **Hub Authorization Rule:** `GameHub` does **not** use class-level `[Authorize]` so anonymous Guest Players can connect freely. **All Host Hub methods** enforce `[Authorize]` individually via the Logto OIDC BFF `HttpOnly` auth cookie.

| Method | Auth Required | Behavior |
| :--- | :--- | :--- |
| `CreateRoom(string hostName, int totalRounds = 10, string providerType = "local", string? externalPlaylistId = null)` | **Auth Cookie (`[Authorize]`)** | Backward-compatible single-tier room creation (`SongsPerRound = 1`); resolves track pool via `IMusicProvider`, creates room + `hostToken`, adds caller to `room:{roomCode}:host`, returns `CreateRoomResultDto`. |
| `CreateGameRoom(string hostName, int totalRounds = 10, int songsPerRound = 5, string providerType = "local", string? externalPlaylistId = null, IReadOnlyList<RoundConfigInputDto>? roundConfigs = null, ScoringMode scoringMode = ScoringMode.Absolute)` | **Auth Cookie (`[Authorize]`)** | Multi-tier `Game -> Rounds -> Songs` room creation (`1–20` rounds, `1–50` songs/round), optional per-round playlist overrides with automatic short-playlist capping (`IsCappedToPlaylist`), and `Absolute` / `Relative` rollup scoring. |
| `JoinRoomAsHost(string roomCode, string hostToken)` | **Auth Cookie (`[Authorize]`) + `hostToken`** | Validates `hostToken` against `host_token_hash` and `host_user_id`, adds connection to `:host`, sends `FullStateSync`. |
| `RecoverHostToken(string roomCode)` | **Auth Cookie (`[Authorize]`)** | Verifies `rooms.host_user_id == callerUserId` when tab `sessionStorage` was lost; rotates/reissues a fresh `hostToken` and sends `FullStateSync`. |
| `JoinRoomAsPlayer(string roomCode, string playerSessionId, string displayName)` | Guest or Auth Cookie | Validates CSPRNG UUIDv4 `playerSessionId`, reads optional `user_id` from `Context.User`, upserts `room_players` with `public_player_id`, adds connection to `:players`, sends `FullStateSync`, notifies Host via `RoomRosterUpdated` (Top 15). |
| `StartNextRound(string roomCode, string hostToken)` / `StartNextSong(string roomCode, string hostToken)` | **Auth Cookie (`[Authorize]`) + `hostToken`** | Validates `hostToken`, picks next unused track from current round's playlist, pre-computes `RevealSchedule`, sets status `Buffering`, invokes `LoadTrack` on `:host`. |
| `CompleteScoreboardReveal(string roomCode, string hostToken)` | **Auth Cookie (`[Authorize]`) + `hostToken`** | Marks bottom-up chunked scoreboard reveal complete so Auto-Advance can transition without waiting for the full reveal hold window. |
| `GetRoomScoreboards(string roomCode)` | Guest or Auth Cookie | Direct `Clients.Caller` RPC returning uncapped sorted dual leaderboards (`RoomScoreboardsDto`) for the current `SongSummary`, `RoundSummary`, or `Finished` screen without crossing `PostgreSignalR`. |
| `ConfirmPlaybackStarted(string roomCode, string hostToken, Guid roundId)` | **Auth Cookie (`[Authorize]`) + `hostToken`** | Fired on `<audio>` `playing` event when `Status == Buffering`; sets `StartedAtUtc`, transitions to `Playing`, broadcasts `RoundStarted` to `:host` and `:players`. |
| `ResumePlayback(string roomCode, string hostToken, Guid roundId, int audioCurrentTimeMs)` | **Auth Cookie (`[Authorize]`) + `hostToken`** | Fired after Host user-gesture resume when `Status == Paused`; accumulates `PausedDurationMs` without resetting `StartedAtUtc` or wiping masks, transitions to `Playing`, and broadcasts `RoundResumed`. |
| `SyncPlaybackTime(string roomCode, string hostToken, Guid roundId, int audioCurrentTimeMs)` | **Auth Cookie (`[Authorize]`) + `hostToken`** | Receives **round-relative** `audioCurrentTimeMs` (`position_ms - startOffsetMs`); adjusts `DriftAdjustmentMs` if `|audioCurrentTimeMs - serverElapsedMs| > 400 ms` and updates `lastKnownAudioOffsetMs`. |
| `FinishGame(string roomCode, string hostToken)` | **Auth Cookie (`[Authorize]`) + `hostToken`** | Transitions room from `RoundSummary` to `Finished` and broadcasts `GameEnded(totalRounds, finalLeaderboard)` (Top 15) to `:host` and `:players`. |
| `SetAutoAdvance(string roomCode, string hostToken, bool enabled, int summaryDurationMs = 10000)` | **Auth Cookie (`[Authorize]`) + `hostToken`** | Toggles automatic `RoundSummary` advancement (manual/`false` by default) and clamps `summaryDurationMs` to `3,000–30,000 ms`; when enabled, the tick loop auto-triggers `StartNextRound` (or `FinishGame` on the final round) after the summary window elapses. |
| `SubmitGuess(string roomCode, string playerSessionId, Guid roundId, string guessText)` | Guest or Auth Cookie | Rejects if `Status != Playing` (e.g., `RoomPaused`), already solved, or within `1,000 ms` cooldown; runs normalizer & Damerau-Levenshtein matcher under room `SemaphoreSlim(1,1)`, sends `GuessAccepted` or `GuessRejected` to Caller, `PlayerSolvedNotification` (with public `PlayerId`) to `:host`, and enqueues `RoundSolveEvent` if solved. |

---

## 5. HTTP Endpoints

| Method & Route | Auth Required | Purpose | Card |
| :--- | :--- | :--- | :--- |
| `GET /health` | Anonymous | Railway container liveness & DB connectivity probe (`503` if DB unreachable or unconfigured outside `Development`) | `001` / `002` |
| `GET /api/health` | Anonymous | SPA / Caddy proxy health probe | `001` (Done) |
| `GET /api/auth/login` | Anonymous | Validates local-only `returnUrl` and initiates Logto OIDC PKCE challenge | `002` |
| `GET /api/auth/callback` | OIDC Callback | Exchanges code with Logto, upserts `users` via `/oidc/me`, sets `HttpOnly` `musically.auth` cookie, redirects to `returnUrl` | `002` |
| `POST /api/auth/logout` | Auth Cookie + CSRF | Clears `HttpOnly` auth cookie and signs out of Logto | `002` |
| `GET /api/auth/signout-callback` | OIDC Callback | Redirects home after Logto sign-out | `002` |
| `GET /api/auth/me` | Anonymous / Optional Cookie | Returns `{ authenticated: false }` or `{ authenticated: true, userId, displayName, avatarUrl, isAdmin }` | `002` |
| `GET /api/profile/me` | Auth Cookie | Fetches authenticated user's profile (`user_id`, `email`, `display_name`, `avatar_url`, `is_admin`) | `002` / `004` |
| `PATCH /api/profile/me` | Auth Cookie | Updates editable profile fields (`display_name`) | `004` |
| `GET /api/profile/me/stats` | Auth Cookie | Returns lifetime player stats (games played, rounds solved, total points, average solve time) | `004` |
| `POST /api/profile/claim-guest` | Auth Cookie | Rate-limited; validates UUIDv4 `playerSessionId`, updates live `RoomRuntimeState`, and links unclaimed (`user_id IS NULL`) `room_players` & `round_results` rows | `004` |
| `GET /media/{trackId}` | Anonymous *(Host asset)* | PoC static MP3 streaming (`EnableRangeProcessing: true`) for `local` demo tracks | `005` |
| `GET /api/music/providers` | Auth Cookie | Lists registered `IMusicProvider` adapters (`local`, `spotify`, etc.) and Host connection status | `005` |
| `GET /api/music/spotify/connect` / `callback` | Auth Cookie | Links Host's Spotify Premium account into encrypted `user_music_connections` (`127.0.0.1` loopback in local dev) | `005` |
| `DELETE /api/music/spotify/disconnect` | Auth Cookie + CSRF | Deletes Host's stored Spotify connection | `005` |
| `GET /api/music/spotify/token` | Auth Cookie | Refreshes & returns short-lived Spotify access token for Host Web Playback SDK | `005` |
| `GET /api/music/spotify/playlists` | Auth Cookie | Lists Host's Spotify playlists for room creation | `005` |
| `GET /api/tracks` / `POST /api/tracks` | Auth Cookie + `is_admin` | Admin-only track catalog listing & management (never exposes full track list to Players) | `005` |
