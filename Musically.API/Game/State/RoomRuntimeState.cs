using Musically.API.Contracts;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game;

/// <summary>
/// Authoritative in-memory state for a single trivia room.
/// All mutations and hot-path reads must hold <see cref="SyncLock"/>.
/// </summary>
public sealed class RoomRuntimeState : IDisposable
{
    public const int WrongGuessCooldownMs = 1000;
    public const int DriftThresholdMs = 400;
    public const int HostDisconnectGraceMs = 3000;
    public const int HostHeartbeatTimeoutMs = 6000;
    public const int DefaultSummaryDurationMs = 10000;
    public const int MinSummaryDurationMs = 3000;
    public const int MaxSummaryDurationMs = 30000;

    public static int ClampSummaryDurationMs(int summaryDurationMs) =>
        Math.Clamp(summaryDurationMs, MinSummaryDurationMs, MaxSummaryDurationMs);

    private readonly char[] _emptyMask = [];
    private char[] _currentTitleMaskChars = [];
    private char[] _currentArtistMaskChars = [];

    public RoomRuntimeState(
        string roomCode,
        Guid hostUserId,
        string hostName,
        string hostTokenHash,
        int totalRounds,
        int songsPerRound = 1,
        ScoringMode scoringMode = ScoringMode.Absolute)
    {
        RoomCode = roomCode;
        HostUserId = hostUserId;
        HostName = hostName;
        HostTokenHash = hostTokenHash;
        TotalRounds = totalRounds;
        SongsPerRound = Math.Max(1, songsPerRound);
        ScoringMode = scoringMode;
        CreatedAtUtc = DateTimeOffset.UtcNow;
        LastHeartbeatPersistedUtc = CreatedAtUtc;
    }

    /// <summary>
    /// Dedicated per-room mutual exclusion lock guarding all mutable room, round, and song state.
    /// </summary>
    public SemaphoreSlim SyncLock { get; } = new(1, 1);

    public async ValueTask<Engine.RoomLockHandle> AcquireLockAsync(CancellationToken cancellationToken = default)
    {
        await SyncLock.WaitAsync(cancellationToken);
        return new Engine.RoomLockHandle(SyncLock);
    }

    public string RoomCode { get; }
    public Guid HostUserId { get; internal set; }
    public string HostName { get; }
    public string HostTokenHash { get; set; }
    public string? DisplayToken { get; set; }
    public string? DisplayTokenHash { get; set; }
    public int TotalRounds { get; }
    public int SongsPerRound { get; set; }
    public ScoringMode ScoringMode { get; set; }
    public string ProviderType { get; set; } = "local";
    public string? ExternalPlaylistId { get; set; }
    public IReadOnlyList<Guid>? PlaylistTrackIds { get; set; }
    public List<RoomRoundPlanState> RoundPlans { get; } = [];
    public Dictionary<Guid, SelectedTrack> TrackMetadataById { get; } = [];
    public DateTimeOffset CreatedAtUtc { get; }

    public RoomStatus Status { get; private set; } = RoomStatus.Lobby;
    public bool IsLobby => Status == RoomStatus.Lobby;
    public bool IsPlaying => Status == RoomStatus.Playing;
    public bool IsPaused => Status == RoomStatus.Paused;
    public bool CanStartNextRound => Status is RoomStatus.Lobby or RoomStatus.SongSummary or RoomStatus.RoundSummary;
    public bool IsActiveSongPhase => Status is RoomStatus.Buffering or RoomStatus.Playing or RoomStatus.Paused;
    public bool IsSummaryPhase => Status is RoomStatus.SongSummary or RoomStatus.RoundSummary;
    public bool IsSummaryOrFinishedPhase => Status is RoomStatus.SongSummary or RoomStatus.RoundSummary or RoomStatus.Finished;
    public bool RequiresHeartbeatPersistence =>
        Status is RoomStatus.Buffering or RoomStatus.Playing or RoomStatus.Paused or RoomStatus.SongSummary or RoomStatus.RoundSummary;
    public bool IsFinished => Status == RoomStatus.Finished;
    public int CurrentRoundNumber { get; set; }
    public int CurrentGameRoundNumber { get; set; }
    public int CurrentSongNumber { get; set; }
    public RoomRoundConfig? CurrentRound { get; set; }
    public SummaryDetailsDto? LastSummaryDetails { get; set; }

    // Round timing & pause state
    public DateTimeOffset? StartedAtUtc { get; set; }
    public DateTimeOffset? PausedAtUtc { get; set; }
    public long PausedDurationMs { get; set; }
    public long DriftAdjustmentMs { get; set; }
    public int LastKnownAudioOffsetMs { get; set; }
    public DateTimeOffset? LastHostHeartbeatUtc { get; set; }
    public DateTimeOffset? HostDisconnectedAtUtc { get; set; }
    public DateTimeOffset LastHeartbeatPersistedUtc { get; set; }
    public bool RoundEndDispatched { get; set; }
    public bool IsStartingRound { get; set; }
    public bool AutoAdvanceEnabled { get; set; }
    public int SummaryDurationMs { get; set; } = DefaultSummaryDurationMs;
    public bool EndSongEarlyEnabled { get; set; } = true;
    public int ScoreboardRevealIntervalMs { get; set; } = ScoreCalculator.DefaultRevealStepIntervalMs;
    public DateTimeOffset? RoundSummaryEnteredAtUtc { get; set; }
    public bool ScoreboardRevealCompleted { get; set; }
    public DateTimeOffset? ScoreboardRevealCompletedAtUtc { get; set; }
    public bool IsAutoAdvancing { get; set; }

    // Reveal tracking (dedupes backward drift so characters never un-reveal or re-emit)
    public HashSet<int> RevealedIndices { get; } = [];
    public HashSet<int> RevealedArtistIndices { get; } = [];

    // Player & solve tracking (Title and Artist are solved independently in any order)
    public Dictionary<string, RoomPlayerState> PlayersBySessionId { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, RoundSolveRecord> SolvedTitlePlayers { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, RoundSolveRecord> SolvedArtistPlayers { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, RoundSolveRecord> SolvedPlayers => SolvedTitlePlayers;
    public Dictionary<string, DateTimeOffset> WrongGuessLastAttemptUtc { get; } = new(StringComparer.Ordinal);
    public HashSet<string> KickedSessionIds { get; } = new(StringComparer.Ordinal);
    public HashSet<Guid> KickedUserIds { get; } = [];
    public HashSet<string> HostConnectionIds { get; } = new(StringComparer.Ordinal);
    public HashSet<string> DisplayConnectionIds { get; } = new(StringComparer.Ordinal);

    public bool IsPlayerKicked(string normalizedSessionId, Guid? userId) =>
        KickedSessionIds.Contains(normalizedSessionId) ||
        (userId.HasValue && KickedUserIds.Contains(userId.Value));

    public RoomPlayerState? FindPlayerByPublicId(Guid publicPlayerId)
    {
        foreach (RoomPlayerState player in PlayersBySessionId.Values)
        {
            if (player.PublicPlayerId == publicPlayerId)
            {
                return player;
            }
        }

        return null;
    }

    public HostActiveSongDto? BuildHostActiveSong()
    {
        if (CurrentRound is null)
        {
            return null;
        }

        int activeGameRound = Math.Max(1, CurrentRound.GameRoundNumber);
        return new HostActiveSongDto(
            CurrentRound.RoundId,
            CurrentRound.CleanTitle,
            CurrentRound.RawTitle,
            CurrentRound.ArtistName,
            CurrentRound.AlbumArtUrl,
            CurrentRound.ProviderType,
            activeGameRound,
            Math.Max(1, CurrentRound.SongNumber),
            GetEffectiveSongsInRound(activeGameRound));
    }

    public string? GetCurrentMask() => GetCurrentTitleMask();

    public string? GetCurrentTitleMask() =>
        CurrentRound is null
            ? null
            : new string(_currentTitleMaskChars.Length > 0 ? _currentTitleMaskChars : _emptyMask);

    public string? GetCurrentArtistMask() =>
        CurrentRound is null
            ? null
            : new string(_currentArtistMaskChars.Length > 0 ? _currentArtistMaskChars : _emptyMask);

    public RoomRoundPlanState? GetRoundPlan(int gameRoundNumber)
    {
        for (int i = 0; i < RoundPlans.Count; i++)
        {
            if (RoundPlans[i].GameRoundNumber == gameRoundNumber)
            {
                return RoundPlans[i];
            }
        }

        return null;
    }

    public int GetEffectiveSongsInRound(int gameRoundNumber) =>
        GetRoundPlan(gameRoundNumber)?.EffectiveSongsCount ?? SongsPerRound;

    public void HydrateRecoveredStatus(RoomStatus recoveredStatus) => Status = recoveredStatus;

    public void BeginBufferingRound(RoomRoundConfig roundConfig)
    {
        TransitionTo(RoomStatus.Buffering, "start next round");
        ResetRoundState(roundConfig);
    }

    public void HydrateRecoveredRound(RoomRoundConfig roundConfig, RoomStatus recoveredStatus)
    {
        Status = recoveredStatus;
        ResetRoundState(roundConfig);
    }

    public void StartPlaying(DateTimeOffset nowUtc)
    {
        TransitionTo(RoomStatus.Playing, "start playback");
        StartedAtUtc = nowUtc;
        PausedAtUtc = null;
        PausedDurationMs = 0;
        DriftAdjustmentMs = 0;
        LastKnownAudioOffsetMs = 0;
        LastHostHeartbeatUtc = nowUtc;
        HostDisconnectedAtUtc = null;
    }

    public void PausePlayback(int elapsedMs, DateTimeOffset nowUtc)
    {
        TransitionTo(RoomStatus.Paused, "pause playback");
        PausedAtUtc = nowUtc;
        LastKnownAudioOffsetMs = elapsedMs;
    }

    public void ResumePlayback(long pausedDeltaMs, DateTimeOffset nowUtc)
    {
        TransitionTo(RoomStatus.Playing, "resume playback");
        PausedDurationMs += pausedDeltaMs;
        PausedAtUtc = null;
        HostDisconnectedAtUtc = null;
        LastHostHeartbeatUtc = nowUtc;
    }

    public void CompleteActiveSong(RoomStatus targetStatus, DateTimeOffset? summaryEnteredAtUtc)
    {
        if (targetStatus is not (RoomStatus.SongSummary or RoomStatus.RoundSummary or RoomStatus.Finished))
        {
            throw new ArgumentOutOfRangeException(nameof(targetStatus), targetStatus, "Active song must end in a summary or finished status.");
        }

        TransitionTo(targetStatus, "complete active song");
        RoundEndDispatched = true;
        RoundSummaryEnteredAtUtc = summaryEnteredAtUtc;
    }

    public void CompleteSummaryOnShrink(RoomStatus targetStatus, DateTimeOffset? summaryEnteredAtUtc)
    {
        if (targetStatus is not (RoomStatus.RoundSummary or RoomStatus.Finished))
        {
            throw new ArgumentOutOfRangeException(nameof(targetStatus), targetStatus, "Summary shrink must end in RoundSummary or Finished.");
        }

        TransitionTo(targetStatus, "finalize summary on queue shrink");
        RoundSummaryEnteredAtUtc = summaryEnteredAtUtc;
        ScoreboardRevealCompleted = false;
        ScoreboardRevealCompletedAtUtc = null;
    }

    public void FinishFromSummary()
    {
        TransitionTo(RoomStatus.Finished, "finish game");
        RoundSummaryEnteredAtUtc = null;
        ScoreboardRevealCompleted = false;
        ScoreboardRevealCompletedAtUtc = null;
        IsAutoAdvancing = false;
    }

    private void TransitionTo(RoomStatus targetStatus, string operation)
    {
        RoomStateMachine.ValidateTransition(Status, targetStatus, operation);
        Status = targetStatus;
    }

    private void ResetRoundState(RoomRoundConfig roundConfig)
    {
        bool startingNewGameRound = roundConfig.GameRoundNumber != CurrentGameRoundNumber || roundConfig.SongNumber == 1;

        CurrentRound = roundConfig;
        CurrentRoundNumber = roundConfig.RoundNumber;
        CurrentGameRoundNumber = roundConfig.GameRoundNumber;
        CurrentSongNumber = roundConfig.SongNumber;
        StartedAtUtc = null;
        PausedAtUtc = null;
        PausedDurationMs = 0;
        DriftAdjustmentMs = 0;
        LastKnownAudioOffsetMs = 0;
        LastHostHeartbeatUtc = null;
        HostDisconnectedAtUtc = null;
        RoundEndDispatched = false;
        RoundSummaryEnteredAtUtc = null;
        ScoreboardRevealCompleted = false;
        ScoreboardRevealCompletedAtUtc = null;
        IsAutoAdvancing = false;
        LastSummaryDetails = null;

        RevealedIndices.Clear();
        RevealedArtistIndices.Clear();
        _currentTitleMaskChars = roundConfig.InitialTitleMask.ToCharArray();
        _currentArtistMaskChars = roundConfig.InitialArtistMask.ToCharArray();
        SolvedTitlePlayers.Clear();
        SolvedArtistPlayers.Clear();
        WrongGuessLastAttemptUtc.Clear();

        foreach (RoomPlayerState player in PlayersBySessionId.Values)
        {
            player.CurrentSongScore = 0;
            player.LastSongPoints = null;
            player.LastRoundPoints = null;
            if (startingNewGameRound)
            {
                player.CurrentRoundScore = 0;
            }
        }
    }

    public void RecomputeAllGameScores()
    {
        if (ScoringMode == ScoringMode.Absolute)
        {
            foreach (RoomPlayerState player in PlayersBySessionId.Values)
            {
                int sum = 0;
                foreach (int pts in player.RoundScoresByRound.Values)
                {
                    sum += pts;
                }

                player.TotalScore = Math.Max(0, sum);
            }

            return;
        }

        HashSet<int> rounds = [];
        foreach (RoomPlayerState player in PlayersBySessionId.Values)
        {
            foreach (int r in player.RoundScoresByRound.Keys)
            {
                rounds.Add(r);
            }
        }

        Dictionary<string, int> totals = new(PlayersBySessionId.Count, StringComparer.Ordinal);
        foreach (string sid in PlayersBySessionId.Keys)
        {
            totals[sid] = 0;
        }

        foreach (int roundNumber in rounds)
        {
            int maxRoundScore = 0;
            foreach (RoomPlayerState player in PlayersBySessionId.Values)
            {
                if (player.RoundScoresByRound.TryGetValue(roundNumber, out int pts) && pts > maxRoundScore)
                {
                    maxRoundScore = pts;
                }
            }

            foreach (RoomPlayerState player in PlayersBySessionId.Values)
            {
                int pts = player.RoundScoresByRound.GetValueOrDefault(roundNumber, 0);
                totals[player.PlayerSessionId] += ScoreCalculator.CalculateRelativeGameScore(pts, maxRoundScore);
            }
        }

        foreach (RoomPlayerState player in PlayersBySessionId.Values)
        {
            player.TotalScore = totals[player.PlayerSessionId];
        }
    }

    public bool TryApplyReveal(int index, char revealedChar) =>
        TryApplyReveal(RevealTarget.Title, index, revealedChar);

    public bool TryApplyReveal(RevealTarget target, int index, char revealedChar)
    {
        if (CurrentRound is null)
        {
            return false;
        }

        char[] maskChars = target == RevealTarget.Artist ? _currentArtistMaskChars : _currentTitleMaskChars;
        HashSet<int> revealed = target == RevealTarget.Artist ? RevealedArtistIndices : RevealedIndices;
        if (index < 0 || index >= maskChars.Length || !revealed.Add(index))
        {
            return false;
        }

        maskChars[index] = revealedChar;
        return true;
    }

    public bool HasPlayerSolvedBoth(string normalizedPlayerSessionId) =>
        SolvedTitlePlayers.ContainsKey(normalizedPlayerSessionId) &&
        SolvedArtistPlayers.ContainsKey(normalizedPlayerSessionId);

    public int ComputeEffectiveElapsedMs(DateTimeOffset nowUtc)
    {
        if (CurrentRound is null || !StartedAtUtc.HasValue)
        {
            return 0;
        }

        DateTimeOffset referenceTime = Status == RoomStatus.Paused && PausedAtUtc.HasValue
            ? PausedAtUtc.Value
            : nowUtc;

        double rawElapsed = (referenceTime - StartedAtUtc.Value).TotalMilliseconds
            - PausedDurationMs
            + DriftAdjustmentMs;

        if (rawElapsed <= 0)
        {
            return 0;
        }

        if (rawElapsed >= int.MaxValue)
        {
            return int.MaxValue;
        }

        return (int)Math.Floor(rawElapsed);
    }

    public bool TryAdjustDrift(int audioCurrentTimeMs, DateTimeOffset nowUtc, out int deltaMs)
    {
        int clampedAudioMs = Math.Max(0, audioCurrentTimeMs);
        LastKnownAudioOffsetMs = clampedAudioMs;
        LastHostHeartbeatUtc = nowUtc;

        int serverElapsedMs = ComputeEffectiveElapsedMs(nowUtc);
        deltaMs = clampedAudioMs - serverElapsedMs;
        if (Math.Abs(deltaMs) > DriftThresholdMs)
        {
            DriftAdjustmentMs += deltaMs;
            return true;
        }

        return false;
    }

    public int GetRemainingWrongGuessCooldownMs(string normalizedPlayerSessionId, DateTimeOffset nowUtc)
    {
        if (!WrongGuessLastAttemptUtc.TryGetValue(normalizedPlayerSessionId, out DateTimeOffset lastAttemptUtc))
        {
            return 0;
        }

        double elapsedMs = (nowUtc - lastAttemptUtc).TotalMilliseconds;
        int remainingMs = WrongGuessCooldownMs - (int)Math.Floor(elapsedMs);
        return remainingMs > 0 ? remainingMs : 0;
    }

    public void RecordWrongGuessAttempt(string normalizedPlayerSessionId, DateTimeOffset nowUtc) =>
        WrongGuessLastAttemptUtc[normalizedPlayerSessionId] = nowUtc;

    public int ActiveConnectedPlayerCount
    {
        get
        {
            int count = 0;
            foreach (RoomPlayerState player in PlayersBySessionId.Values)
            {
                if (player.IsConnected)
                {
                    count++;
                }
            }

            return count;
        }
    }

    public bool HaveAllActivePlayersSolved()
    {
        int activeCount = 0;
        foreach (RoomPlayerState player in PlayersBySessionId.Values)
        {
            if (!player.IsConnected)
            {
                continue;
            }

            activeCount++;
            if (!HasPlayerSolvedBoth(player.PlayerSessionId))
            {
                return false;
            }
        }

        return activeCount > 0;
    }

    public void Dispose() => SyncLock.Dispose();
}
