# Strongly-Typed SignalR & HTTP Contract

> **Status:** Proposed for Review (`Card 001`)  
> **Target Hub Route:** `/hubs/game`

---

## 1. SignalR Connection & Transport Rules

Clients **must** pin directly to WebSockets to guarantee sticky routing through Railway's edge proxy without HTTP negotiate failures:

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

* **`onreconnected` Resync:** Immediately invoke `JoinRoomAsPlayer(roomCode, playerSessionId, displayName)` or `JoinRoomAsHost(roomCode, hostToken)`. The server re-adds the new `ConnectionId` to the appropriate SignalR group and sends `FullStateSync`.

---

## 2. Group Topology & Payload Discipline

| Target | Members | Purpose | Payload Ceiling |
| :--- | :--- | :--- | :--- |
| `room:{roomCode}:host` | Authenticated Host connection(s) | Rich telemetry (`LoadTrack`, `PlayerSolvedNotification`, `RoomRosterUpdated`, round lifecycle) | `< 1 KB` per event |
| `room:{roomCode}:players` | All active Player connections in room | Delta-only board events (`RoundStarted`, `RevealCharacters`, `RoundEnded`) | `< 1 KB` per event |
| `Clients.Caller` | Requesting connection | Private feedback (`GuessAccepted`, `GuessRejected`, `FullStateSync`) | `FullStateSync` may use PostgreSignalR payload table fallback |

---

## 3. Server-to-Client Contract (`IGameClient`)

```csharp
public interface IGameClient
{
    // Host-only commands
    Task LoadTrack(Guid roundId, string audioUrl, int durationMs);
    Task PlayerSolvedNotification(string playerId, string displayName, int pointsAwarded, int totalScore, int solveTimeMs);
    Task RoomRosterUpdated(int activePlayerCount, IReadOnlyList<PlayerSummaryDto> topPlayers);

    // Shared Host + Player delta events
    Task RoundStarted(Guid roundId, int roundNumber, int totalRounds, string initialMask, int durationMs);
    Task RevealCharacters(Guid roundId, IReadOnlyList<CharRevealDto> reveals);
    Task RoundEnded(Guid roundId, string title, string artist, IReadOnlyList<PlayerSummaryDto> leaderboard);

    // Caller-specific responses
    Task GuessAccepted(Guid roundId, int pointsAwarded, int totalScore, int rankInRound);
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
    Finished = 5
}

public sealed record CharRevealDto(int Index, char Char);

public sealed record PlayerSummaryDto(string PlayerSessionId, string DisplayName, int TotalScore, int? LastRoundPoints);

public sealed record CreateRoomResultDto(string RoomCode, string HostToken);

public sealed record RoomSyncSnapshotDto(
    string RoomCode,
    RoomStatus Status,
    int RoundNumber,
    int TotalRounds,
    Guid? CurrentRoundId,
    string? CurrentMask,
    int ElapsedMs,
    int DurationMs,
    bool HasSolvedCurrentRound,
    int CallerTotalScore,
    string? HostAudioUrl,
    int? HostLastKnownAudioOffsetMs,
    IReadOnlyList<PlayerSummaryDto> TopPlayers);
```

> **Note on `HostAudioUrl`:** Only populated when `FullStateSync` is sent to an authenticated Host; always `null` for Players so MP3 URLs are never leaked to player clients.

---

## 4. Client-to-Server Contract (`GameHub`)

| Method | Caller | Behavior |
| :--- | :--- | :--- |
| `CreateRoom(string hostName)` | Prospective Host | Creates room + `hostToken`, adds caller to `room:{roomCode}:host`, returns `CreateRoomResultDto`. |
| `JoinRoomAsHost(string roomCode, string hostToken)` | Host (or reconnecting Host) | Validates `hostToken` against `host_token_hash`, adds connection to `:host`, sends `FullStateSync`. |
| `JoinRoomAsPlayer(string roomCode, string playerSessionId, string displayName)` | Player (or reconnecting Player) | Registers/updates player in memory (and async DB upsert), adds connection to `:players`, sends `FullStateSync`, notifies Host via `RoomRosterUpdated`. |
| `StartNextRound(string roomCode, string hostToken)` | Host | Validates `hostToken`, picks next track, pre-computes `RevealSchedule`, sets status `Buffering`, invokes `LoadTrack` on `:host`. |
| `ConfirmPlaybackStarted(string roomCode, string hostToken, Guid roundId)` | Host | Fired on `<audio>` `playing` event; sets `StartedAtUtc`, transitions to `Playing`, broadcasts `RoundStarted` to `:host` and `:players`. |
| `SyncPlaybackTime(string roomCode, string hostToken, Guid roundId, int audioCurrentTimeMs)` | Host | Adjusts `DriftAdjustmentMs` if `|audioCurrentTimeMs - serverElapsedMs| > 400 ms` and updates `lastKnownAudioOffsetMs`. |
| `SubmitGuess(string roomCode, string playerSessionId, Guid roundId, string guessText)` | Player | Checks solved state + 1,000 ms cooldown, runs normalizer & Damerau-Levenshtein matcher under room `SemaphoreSlim(1,1)`, sends `GuessAccepted` or `GuessRejected` to Caller, `PlayerSolvedNotification` to `:host`, and enqueues `RoundSolveEvent` if solved. |

---

## 5. HTTP Endpoints

| Method & Route | Purpose | Card |
| :--- | :--- | :--- |
| `GET /health` | Railway container liveness & DB connectivity probe | `001` (Done) |
| `GET /api/health` | SPA / Caddy proxy health probe | `001` (Done) |
| `GET /media/{trackId}` | PoC static MP3 streaming (`EnableRangeProcessing: true`) for Host `<audio>` | `005` |
| `GET /api/tracks` / `POST /api/tracks` *(Optional)* | Track catalog management for PoC setup | `005` |
