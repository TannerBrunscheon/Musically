# SignalR Contract (`GameHub` & `IGameClient`)

- **Hub Route:** `/hubs/game`
- **Transport:** Clients pin `skipNegotiation: true` + `HttpTransportType.WebSockets` (same-origin Caddy proxy attaches `HttpOnly` `musically.auth` cookie automatically; restart connection after sign-in/out).
- **Authorization:** **No** class-level `[Authorize]` on `GameHub` so Guest Players connect freely. Every Host Hub method enforces `[Authorize]` + verified `host_user_id` + SHA-256 `hostToken`.
- **Group Topology & Payload Ceiling:**
  - `room:{roomCode}:host` — Host telemetry (`< 1 KB` tick/guess, `< 4 KB` capped Top-15).
  - `room:{roomCode}:players` — Delta-only board events (`< 1 KB` tick/guess, `< 4 KB` capped Top-15).
  - `Clients.Caller` — Private feedback & uncapped direct RPCs (`GuessAccepted`, `GuessRejected`, `FullStateSync`, `GetRoomScoreboards` — bypass `PostgreSignalR`).

## Server -> Client (`IGameClient`)
- **Host-only:** `LoadTrack(roundId, providerType, playbackUri, startOffsetMs, durationMs)`, `PlayerSolvedNotification(playerId, displayName, target, pointsAwarded, totalScore, solveTimeMs, fullySolved)`, `RoomRosterUpdated(activePlayerCount, topPlayers)`.
- **Room broadcasts (`:host` + `:players`):** `RoundStarted(roundId, roundNumber, totalRounds, initialTitleMask, initialArtistMask, durationMs)`, `SongContextUpdated(SongContextDto)`, `RevealCharacters(roundId, reveals)`, `RoundPaused(roundId, elapsedMs)`, `RoundResumed(roundId, elapsedMs)`, `RoundEnded(roundId, title, artist, albumArtUrl, leaderboard)`, `StageSummaryUpdated(SummaryDetailsDto)`, `GameEnded(totalRounds, finalLeaderboard)`.
- **Caller-only:** `GuessAccepted(roundId, target, pointsAwarded, totalScore, rankInRound, fullySolved)`, `GuessRejected(roundId, reason, cooldownMs)`, `FullStateSync(RoomSyncSnapshotDto)`.

## Client -> Server (`GameHub`)
- `CreateRoom(hostName, totalRounds=10, providerType="local", externalPlaylistId=null)` (`[Authorize]`)
- `CreateGameRoom(hostName, totalRounds=10, songsPerRound=5, providerType="local", externalPlaylistId=null, roundConfigs=null, scoringMode=Absolute)` (`[Authorize]`)
- `JoinRoomAsHost(roomCode, hostToken)` (`[Authorize]`) · `RecoverHostToken(roomCode)` (`[Authorize]`)
- `JoinRoomAsPlayer(roomCode, playerSessionId, displayName)` (Guest or Auth)
- `StartNextRound(roomCode, hostToken)` / `StartNextSong(roomCode, hostToken)` (`[Authorize]`)
- `ConfirmPlaybackStarted(roomCode, hostToken, roundId)` · `ResumePlayback(roomCode, hostToken, roundId, audioCurrentTimeMs)` · `SyncPlaybackTime(roomCode, hostToken, roundId, audioCurrentTimeMs)` (`[Authorize]`)
- `SetAutoAdvance(roomCode, hostToken, enabled, summaryDurationMs=10000)` · `CompleteScoreboardReveal(roomCode, hostToken)` · `FinishGame(roomCode, hostToken)` (`[Authorize]`)
- `SubmitGuess(roomCode, playerSessionId, roundId, guessText)` (Guest or Auth)
- `GetRoomScoreboards(roomCode)` · `GetLobbyPlayersPage(roomCode, hostToken, page, pageSize)`
