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

## 2. Stage-Aware Inactivity Timeouts, Buffering Skip & `LastHostConnectionLostUtc`

| Stage | Idle / Grace Window | Anchor Clock | Effect When Triggered |
|---|---|---|---|
| **`Playing` (`0` Host)** | **`3 s` auto-pause, then `1 hr` Paused** | `HostDisconnectedAtUtc` -> `PausedAtUtc` | Auto-pauses playback after `3 s`, freezes `heartbeat_utc` while paused without host, and finishes `1 hr` after pausing if host does not return. |
| **`Buffering` (`> 0` or `0` Host)** | **5 minutes** | `LastActivityUtc` (entry to `Buffering`) | Advances/skips to the next song (`SongSummary` / `RoundSummary` / `Finished`) without incrementing `SongsPlayed` (preserving `SongsPlayed == 0` when no song played). |
| **`Paused` (`> 0` or `0` Host)** | **1 hour** | Connected: `PausedAtUtc ?? LastActivityUtc` · Disconnected: `LastHostConnectionLostUtc ?? PausedAtUtc ?? LastActivityUtc` | Auto-transitions to `Finished` via `GameFinishedEvent`, rolling up completed songs and persisting Replay/stats if `SongsPlayed > 0`. |
| **`Lobby` (`> 0` or `0` Host)** | **3 hours** | Connected: `LastActivityUtc` · Disconnected: `LastHostConnectionLostUtc ?? LastActivityUtc` | Auto-transitions unstarted room (`SongsPlayed == 0`) to `Finished` via `GameFinishedEvent` (excluded from career stats/Replay). |
| **`SongSummary` / `RoundSummary`** | **1 hour** (manual advance) | Connected: `LastActivityUtc` · Disconnected: `LastHostConnectionLostUtc ?? LastActivityUtc` | Auto-transitions to `Finished` via `GameFinishedEvent` + rolls up round & persists Replay/stats. |

- **Execution Mechanism (`RoomGrain`):** While `Status != RoomStatus.Finished`, `RoomGrain` arms a lightweight `15 s` inactivity timer with `KeepAlive = true` evaluating `LifecycleDecisions.EvaluateInactivityTimeout(state, nowUtc)`.
- **Activity & Disconnect Anchors:** `LastActivityUtc` refreshes on genuine activity (`RoomCreated`, `HostJoined`, `HostTokenRecovered`, `PlayerJoined`, `RoundStarted`, `PlaybackStarted`, `PlaybackResumed`, `PartSolved`, `RoundCompleted`, queue/options edits); `LastHostConnectionLostUtc` records when `HostConnectionIds.Count == 0` and clears back to `null` when a host reconnects.

---

## 3. Proactive `/host` Banner, State-Matched Protection & Bounded Recovery

- **Proactive `/host` Load Check & `CreateGameRoom` Protection:** Opening `/host` (authenticated with no active `roomCode`) queries `GetActiveHostRoom()`, silently finishing any unattached rooms already past their state-matched window (`>= 3 hr` `Lobby`, `>= 1 hr` active). If a single most-recent open room remains inside its grace window (connected OR disconnected), `/host` renders `HostActiveRoomConflictBanner` immediately offering **Open Room {code}** (1-click `RecoverHostToken` + rejoin) and **Close Room {code}** (`CloseOpenHostRoom`, switching to **End Existing Room & Create New** on a `CreateGameRoom` conflict).
- **Bounded Startup Recovery (`ClaimAbandonedActiveRoomsAsync` + `WakeRecoveredRoomAsync`):** Expires stale rows older than **`3 hours` (`Lobby`)** or **`65 minutes` (`Active`)** (`heartbeat_utc` in PostgreSQL & InMemory) straight to `Finished`, then atomically leases stale active rooms (`owner_instance_id` + fresh `heartbeat_utc`) returning claimed `room_code` strings only. `RoomRecoveryService` wakes each claimed grain via `IRoomGrain.WakeRecoveredRoomAsync()`, which hydrates state solely from `room_snapshots` + tail `room_events` (`RoomSnapshotMapper.Restore` / `RoomEventStream.Replay`) and emits catch-up reveal deltas — no relational recovery record or snapshot attachment is involved.
- **Post-`Finished` Grain Eviction:** Once `Status == Finished` and connected clients hit `0`, `RoomGrain` drains `IRoomEventSink`, disposes timers, and calls `this.DeactivateOnIdle()` (with Orleans `CollectionAge = 2m` backstop); Replay and guest-claim reads hit PostgreSQL cleanly without waking finished grains.
