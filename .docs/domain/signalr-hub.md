# SignalR Contract (`GameHub` & `IGameClient`)

- **Hub Route:** `/hubs/game`
- **Transport:** Clients pin `skipNegotiation: true` + `HttpTransportType.WebSockets` (same-origin Caddy proxy attaches `HttpOnly` `musically.auth` cookie automatically; restart connection after sign-in/out).
- **Authorization:** **No** class-level `[Authorize]` on `GameHub` so Guest Players connect freely. Every Host Hub method enforces `[Authorize]` + verified `host_user_id` + SHA-256 `hostToken`.
- **Group Topology & Payload Ceiling:**
  - `room:{roomCode}:host` — Host telemetry, audio commands, live solve feed (`< 1 KB` tick/guess, `< 4 KB` capped Top-15).
  - `room:{roomCode}:display` — Read-only silent Stage Display (`DisplayToken` auth); receives room gameplay/summary/roster events, zero `LoadTrack`/`playbackUri`/spoilers (`< 1 KB` tick, `< 4 KB` Top-15).
  - `room:{roomCode}:players` — Delta-only board events (`< 1 KB` tick/guess, `< 4 KB` capped Top-15).
  - `Clients.Caller` — Private feedback & uncapped direct RPCs (`GuessAccepted`, `GuessRejected`, `FullStateSync`, `GetRoomScoreboards`, `GetUpcomingQueue`, `GetModerationRoster`, `KickedFromRoom`, `DisplayTokenRevoked` — bypass `PostgreSignalR`).

## Server -> Client (`IGameClient`)
- **Host-only (`:host`):** `LoadTrack(roundId, providerType, playbackUri, startOffsetMs, durationMs)`, `PlayerSolvedNotification(playerId, displayName, target, pointsAwarded, totalScore, solveTimeMs, fullySolved)`, `HostSongMetadataUpdated(HostActiveSongDto)`, `RoomQueueUpdated(RoomQueueSnapshotDto)`.
- **Host + Stage (`:host` + `:display`):** `RoomRosterUpdated(activePlayerCount, topPlayers)`.
- **Room broadcasts (`:host` + `:display` + `:players`):** `RoundStarted(roundId, roundNumber, totalRounds, initialTitleMask, initialArtistMask, durationMs)`, `SongContextUpdated(SongContextDto)`, `RevealCharacters(roundId, reveals)`, `RoundPaused(roundId, elapsedMs)`, `RoundResumed(roundId, elapsedMs)`, `RoundEnded(roundId, title, artist, albumArtUrl, leaderboard)`, `StageSummaryUpdated(SummaryDetailsDto)`, `StandingsUpdated(SummaryDetailsDto?, IReadOnlyList<PlayerSummaryDto>)`, `ScoreboardRevealCompleted()`, `RoomOptionsUpdated(RoomOptionsDto)`, `GameEnded(totalRounds, finalLeaderboard)`.
- **Caller-only:** `GuessAccepted(...)`, `GuessRejected(roundId, reason, cooldownMs)`, `FullStateSync(RoomSyncSnapshotDto)`, `KickedFromRoom(roomCode, reason)`, `DisplayTokenRevoked(roomCode)`.

## Client -> Server (`GameHub`)
- **Room & Auth:** `GetActiveHostRoom()`, `CloseOpenHostRoom(roomCode)`, `CreateRoom(...)`, `CreateGameRoom(...)`, `ReplaceAndCreateGameRoom(...)`, `JoinRoomAsHost(roomCode, hostToken)`, `RecoverHostToken(roomCode)` (`[Authorize]`); `JoinRoomAsPlayer(roomCode, playerSessionId, displayName)` (Guest or Auth); `JoinRoomAsDisplay(roomCode, displayToken)` (Read-only Stage, Anonymous).
- **Stage Token (`[Authorize]`):** `GetDisplayToken(roomCode, hostToken)` · `RegenerateDisplayToken(roomCode, hostToken)`.
- **Transport & Options (`[Authorize]`):** `StartNextRound` · `StartNextSong` · `ConfirmPlaybackStarted` · `PausePlayback(roomCode, hostToken, roundId)` · `ResumePlayback` · `SkipCurrentSong(roomCode, hostToken, roundId)` · `SyncPlaybackTime` · `SetAutoAdvance` · `UpdateRoomOptions(roomCode, hostToken, UpdateRoomOptionsInputDto)` · `CompleteScoreboardReveal` · `FinishGame`.
- **Queue Editor (`[Authorize]`):** `GetUpcomingQueue(roomCode, hostToken)` · `SearchRoundPlaylistTracks(roomCode, hostToken, gameRoundNumber, query?, limit)` · `ReorderRoundQueue(roomCode, hostToken, gameRoundNumber, orderedUpcomingTrackIds)` · `ReplaceQueuedTrack(roomCode, hostToken, gameRoundNumber, songNumber, replacementTrackId)` · `AddTrackToRoundQueue(roomCode, hostToken, gameRoundNumber, trackId)` · `RemoveQueuedTrack(roomCode, hostToken, gameRoundNumber, songNumber)` · `SetRoundSongCount(roomCode, hostToken, gameRoundNumber, targetSongCount)` · `ShuffleRoundQueue(roomCode, hostToken, gameRoundNumber)` · `UpdateRoundPlaylist(roomCode, hostToken, gameRoundNumber, providerType, externalPlaylistId, playlistName?)`.
- **Moderation (`[Authorize]`):** `GetModerationRoster(roomCode, hostToken, search?, page, pageSize)` · `AdjustPlayerScore(roomCode, hostToken, playerId, gameRoundNumber, deltaPoints, reason?)` · `KickPlayer(roomCode, hostToken, playerId, reason?)`.
- **Player / Shared Read & Stage Sync:** `SubmitGuess(roomCode, playerSessionId, roundId, guessText)` · `GetRoomScoreboards(roomCode)` · `GetRoomPlayersPage(roomCode, page, pageSize)` (`[Authorize]`) · `GetDisplayPlayersPage(roomCode, displayToken, page, pageSize)` (Read-only Stage) · `NotifyStageRevealCompleted(roomCode, displayToken)` (Read-only Stage).
