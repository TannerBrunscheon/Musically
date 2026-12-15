# Room Lifecycle, Abandonment Timeouts & Eviction

Authoritative specification for explicit room termination, stage-aware inactivity timeouts, new-room replacement cleanup, bounded crash recovery, and post-finish grain eviction (`#43`).

---

## 1. Uniform `* -> Finished` Transition & Zero-Song Exclusion

- **Single Terminal State:** Every non-`Finished` room status (`Lobby`, `Buffering`, `Playing`, `Paused`, `SongSummary`, `RoundSummary`) may transition to `RoomStatus.Finished` via `GameFinishedEvent` (explicit Host action, stage inactivity timeout, prior-room cleanup, or startup expiration).
- **Host Controls (`HostView`):**
  - During `Lobby`, the Host console exposes **Close Room** (single-click abandon).
  - Once gameplay has started (`Buffering`, `Playing`, `Paused`, `SongSummary`, `RoundSummary`), the Host console exposes **End Game** with a lightweight confirmation guard before calling `FinishGame`.
- **Zero-Song Recording Gate (`SongsPlayed == 0`):**
  - Always persist `GameFinishedEvent` and transition `rooms.status = 'Finished'` so zero-song rooms never linger open.
  - Only rooms where at least one song began playing (`SongsPlayed > 0` / entered `Playing` or later) finalize round rollups, update career `GamesPlayed`, and appear in Replay / game history listings. Rooms abandoned in `Lobby` or initial `Buffering` before any song starts skip career `GamesPlayed` inflation and history clutter.

---

## 2. Stage-Aware Inactivity Timeouts & `LastActivityUtc`

| Stage | Idle / Abandonment Window | Trigger Condition | Effect |
|---|---|---|---|
| **`Buffering`** | **5 minutes** | Elapsed since entering `Buffering` without `ConfirmPlaybackStarted` | Auto-transition to `Finished` via `GameFinishedEvent` + broadcast `GameEnded`. |
| **`Paused`** | **15 minutes** | Elapsed since `Host` disconnected or entered `Paused` without resume | Auto-transition to `Finished` via `GameFinishedEvent`; while host is disconnected in `Paused`, `heartbeat_utc` stops extending. |
| **`Lobby` / manual `Summary`** | **60 minutes** | Elapsed since `LastActivityUtc` with no active gameplay/resume/join/options change | Auto-transition to `Finished` via `GameFinishedEvent`. |

- **Execution Mechanism (`RoomGrain`):** While `Status != RoomStatus.Finished`, `RoomGrain` arms a lightweight `10–15 s` inactivity timer with `KeepAlive = true` (preventing `CollectionAge = 2m` from silently stranding open `Lobby` or `Paused` grains before timeout) that evaluates `LifecycleDecisions.EvaluateInactivityTimeout(state, nowUtc)`.
- **`LastActivityUtc` Refresh Rules:** Initialized to `CreatedAtUtc`, persisted in `RoomSnapshot`, and refreshed on genuine activity (`HostJoined`, `HostTokenRecovered`, `PlayerJoined`, `PlaybackStarted`, `PlaybackResumed`, `RoundStarted`, `RoundCompleted`, `PartSolved`, queue/options changes)—never bumped by background disconnect/timeout/timer-poll ticks.

---

## 3. Prior Open Room Cleanup & Bounded Recovery

- **Host `CreateRoom` Replacement:** Creating a new room inspects open prior rooms (`Status != Finished`) owned by `hostUserId`:
  - Any unattached prior room (`HostConnectionIds.Count == 0`, active or dehydrated) finishes automatically.
  - If an open prior room still has an active host connection (`HostConnectionIds.Count > 0`), `CreateRoom` rejects by default with an actionable prompt offering **"End Existing Room & Create New"** (`replaceExistingRoom: true`), ensuring stale reconnect sockets never block a host who refreshed and retried.
- **Bounded Startup Recovery (`ClaimAbandonedActiveRoomsAsync`):** On startup/sweep, expire stale `Lobby` rows (`> 60 minutes` since `heartbeat_utc`) and dead active rows (`Buffering`/`Playing`/`Paused`/`SongSummary`/`RoundSummary`, `> 30 minutes` since `heartbeat_utc`) directly to `Finished` in PostgreSQL instead of rehydrating dead rooms into `RoomGrain`s.
- **Post-`Finished` Grain Eviction:** Once `Status == Finished` and connected clients hit `0`, `RoomGrain` drains `IRoomEventSink`, disposes timers, and calls `this.DeactivateOnIdle()` (with Orleans `CollectionAge = 2m` backstop). Post-game Replay and guest-claim lookups read PostgreSQL cleanly without waking finished grains.
