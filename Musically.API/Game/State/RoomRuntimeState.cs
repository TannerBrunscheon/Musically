using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Raffles;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Authoritative in-memory state for a single trivia room, mutated exclusively inside
/// its owning <c>RoomGrain</c> actor turn or deterministic test/replay left-folds.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Authoritative single-room runtime state container")]
public sealed class RoomRuntimeState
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

    public static RoomOptionsDto NormalizeOptions(RoomOptionsDto options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return options with
        {
            Scoring = NormalizeScoringRules(options.Scoring ?? new ScoringRulesDto()),
            Reveals = NormalizeRevealRules(options.Reveals ?? new RevealRulesDto()),
            Matching = NormalizeMatchingRules(options.Matching ?? new MatchingRulesDto()),
            Pacing = NormalizePacingRules(options.Pacing ?? new PacingRulesDto()),
            SummaryDurationMs = ClampSummaryDurationMs(options.SummaryDurationMs),
            ScoreboardRevealIntervalMs = ScoreCalculator.ValidateRevealStepIntervalMs(options.ScoreboardRevealIntervalMs),
            Raffles = options.Raffles ?? RaffleOptionsDto.CreateDefault(enabled: true)
        };
    }

    public static ScoringRulesDto NormalizeScoringRules(ScoringRulesDto scoring)
    {
        int maxPoints = Math.Clamp(scoring.MaxSongPoints, 100, 10000);
        int minFloor = Math.Clamp(scoring.MinFloorPoints, 0, maxPoints);
        int titleShare = Math.Clamp(scoring.TitlePointSharePercent, 0, 100);
        int penalty = Math.Clamp(scoring.WrongGuessPenalty, 0, maxPoints);
        int relativeTarget = Math.Clamp(scoring.RelativeRoundTargetPoints, 100, 10000);
        return scoring with
        {
            MaxSongPoints = maxPoints,
            MinFloorPoints = minFloor,
            TitlePointSharePercent = titleShare,
            WrongGuessPenalty = penalty,
            RelativeRoundTargetPoints = relativeTarget
        };
    }

    public static RevealRulesDto NormalizeRevealRules(RevealRulesDto reveals) =>
        reveals with
        {
            MaxRevealPercent = Math.Clamp(reveals.MaxRevealPercent, 0, 100),
            InitialSilenceSeconds = Math.Clamp(reveals.InitialSilenceSeconds, 0, 60),
            FinalRevealBufferSeconds = Math.Clamp(reveals.FinalRevealBufferSeconds, 0, 30)
        };

    public static MatchingRulesDto NormalizeMatchingRules(MatchingRulesDto matching) =>
        matching with
        {
            WrongGuessCooldownMs = Math.Clamp(matching.WrongGuessCooldownMs, 0, 10000),
            MaxGuessesPerSong = matching.MaxGuessesPerSong.HasValue
                ? Math.Clamp(matching.MaxGuessesPerSong.Value, 1, 50)
                : null
        };

    public static PacingRulesDto NormalizePacingRules(PacingRulesDto pacing)
    {
        int threshold = pacing.EndSongEarlyMode switch
        {
            EndSongEarlyMode.PercentSolved => Math.Clamp(pacing.EndSongEarlyThreshold, 1, 100),
            EndSongEarlyMode.FirstNSolvers => Math.Clamp(pacing.EndSongEarlyThreshold, 1, 100),
            _ => Math.Clamp(pacing.EndSongEarlyThreshold, 0, 100)
        };
        return pacing with
        {
            EndSongEarlyThreshold = threshold
        };
    }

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
        ScoringMode scoringMode = ScoringMode.Absolute,
        DateTimeOffset? createdAtUtc = null,
        RoomOptionsDto? options = null)
    {
        RoomCode = roomCode;
        HostUserId = hostUserId;
        HostName = hostName;
        HostTokenHash = hostTokenHash;
        TotalRounds = totalRounds;
        SongsPerRound = Math.Max(1, songsPerRound);
        Options = NormalizeOptions(options ?? new RoomOptionsDto(
            Scoring: new ScoringRulesDto(ScoringMode: scoringMode),
            Reveals: new RevealRulesDto(),
            Matching: new MatchingRulesDto(),
            Pacing: new PacingRulesDto()));
        CreatedAtUtc = createdAtUtc ?? DateTimeOffset.UtcNow;
        LastActivityUtc = CreatedAtUtc;
        LastHeartbeatPersistedUtc = CreatedAtUtc;
    }

    private IRoomEventSink? _eventSink;

    /// <summary>
    /// Ordered causal event log for deterministic replay and asynchronous persistence.
    /// Must only be appended inside a single-threaded <c>RoomGrain</c> turn or deterministic replay.
    /// </summary>
    public RoomEventStream EventStream { get; } = new();

    internal void AttachEventSink(IRoomEventSink? sink) => _eventSink = sink;

    internal RoomEventEnvelope RecordAndApplyEvent(RoomEvent payload, DateTimeOffset occurredAtUtc)
    {
        RoomEventEnvelope envelope = EventStream.AppendAndApply(this, payload, occurredAtUtc);
        if (_eventSink is not null && payload.Value is not CharRevealedEvent)
        {
            RoomRelationalProjection? projection = RoomRelationalProjection.Capture(this, payload);
            _eventSink.TryEnqueueEvent(envelope, projection);
            if (payload.Value is RoundStartedEvent or RoundCompletedEvent or QueueShrunkSummaryCompletedEvent or GameFinishedEvent)
            {
                _eventSink.TryEnqueueSnapshot(RoomSnapshotMapper.Capture(this), envelope.Seq, occurredAtUtc);
            }
        }

        return envelope;
    }

    internal void RecordAndApplyEvents(IEnumerable<RoomEvent> payloads, DateTimeOffset occurredAtUtc)
    {
        foreach (RoomEvent payload in payloads)
        {
            RecordAndApplyEvent(payload, occurredAtUtc);
        }
    }

    public string RoomCode { get; }
    public Guid HostUserId { get; internal set; }
    public string HostName { get; }
    public string HostTokenHash { get; internal set; }
    public string? DisplayToken { get; internal set; }
    public string? DisplayTokenHash { get; internal set; }
    public int TotalRounds { get; internal set; }
    public int SongsPerRound { get; internal set; }
    public RoomOptionsDto Options { get; internal set; }
    public ScoringMode ScoringMode => Options.Scoring.ScoringMode;
    public string ProviderType { get; internal set; } = "local";
    public string? ExternalPlaylistId { get; internal set; }
    public IReadOnlyList<Guid>? PlaylistTrackIds { get; internal set; }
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
        Status is RoomStatus.Buffering or RoomStatus.Playing or RoomStatus.SongSummary or RoomStatus.RoundSummary ||
        (Status == RoomStatus.Paused && HostConnectionIds.Count > 0);
    public bool IsFinished => Status == RoomStatus.Finished;
    public DateTimeOffset LastActivityUtc { get; internal set; }
    public int SongsPlayed { get; internal set; }
    public int CurrentRoundNumber { get; internal set; }
    public int CurrentGameRoundNumber { get; internal set; }
    public int CurrentSongNumber { get; internal set; }
    public RoomRoundConfig? CurrentRound { get; internal set; }
    public SummaryDetailsDto? LastSummaryDetails { get; internal set; }

    // Round timing & pause state
    public DateTimeOffset? StartedAtUtc { get; internal set; }
    public DateTimeOffset? PausedAtUtc { get; internal set; }
    public long PausedDurationMs { get; internal set; }
    public long DriftAdjustmentMs { get; internal set; }
    public int LastKnownAudioOffsetMs { get; internal set; }
    public DateTimeOffset? LastHostHeartbeatUtc { get; internal set; }
    public DateTimeOffset? HostDisconnectedAtUtc { get; internal set; }
    public DateTimeOffset? LastHostConnectionLostUtc { get; internal set; }
    public DateTimeOffset LastHeartbeatPersistedUtc { get; internal set; }
    public bool RoundEndDispatched { get; internal set; }
    public bool IsStartingRound { get; internal set; }
    public bool AutoAdvanceEnabled => Options.AutoAdvanceEnabled;
    public int SummaryDurationMs => Options.SummaryDurationMs;
    public bool EndSongEarlyEnabled => Options.Pacing.EndSongEarlyMode != EndSongEarlyMode.Off;
    public int ScoreboardRevealIntervalMs => Options.ScoreboardRevealIntervalMs;
    public DateTimeOffset? RoundSummaryEnteredAtUtc { get; internal set; }
    public int RevealedStepIndex { get; internal set; }
    public int TotalRevealSteps { get; internal set; }
    public DateTimeOffset? LastRevealStepAdvancedAtUtc { get; internal set; }
    public bool ScoreboardRevealCompleted { get; internal set; }
    public DateTimeOffset? ScoreboardRevealCompletedAtUtc { get; internal set; }
    public bool ShowJoinQrOverlay { get; internal set; }
    public bool IsAutoAdvancing { get; internal set; }

    // Reveal tracking (dedupes backward drift so characters never un-reveal or re-emit)
    public HashSet<int> RevealedIndices { get; } = [];
    public HashSet<int> RevealedArtistIndices { get; } = [];

    // Player & solve tracking (Title and Artist are solved independently in any order)
    public Dictionary<string, RoomPlayerState> PlayersBySessionId { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, RoundSolveRecord> SolvedTitlePlayers { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, RoundSolveRecord> SolvedArtistPlayers { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, RoundSolveRecord> SolvedPlayers => SolvedTitlePlayers;
    public Dictionary<string, DateTimeOffset> WrongGuessLastAttemptUtc { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> GuessAttemptsBySessionId { get; } = new(StringComparer.Ordinal);
    public HashSet<string> PassedSessionIds { get; } = new(StringComparer.Ordinal);
    public RoomRaffleState Raffles { get; } = new();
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

    public string? GetCurrentTitleMask()
    {
        if (CurrentRound is null)
        {
            return null;
        }

        if (Options.Matching.RequiredTargets == RequiredTargets.ArtistOnly)
        {
            return string.Empty;
        }

        return new string(_currentTitleMaskChars.Length > 0 ? _currentTitleMaskChars : _emptyMask);
    }

    public string? GetCurrentArtistMask()
    {
        if (CurrentRound is null)
        {
            return null;
        }

        if (Options.Matching.RequiredTargets == RequiredTargets.TitleOnly)
        {
            return string.Empty;
        }

        return new string(_currentArtistMaskChars.Length > 0 ? _currentArtistMaskChars : _emptyMask);
    }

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

    public void HydrateRecoveredStatus(RoomStatus recoveredStatus)
    {
        Status = recoveredStatus;
        if (recoveredStatus is RoomStatus.Playing or RoomStatus.Paused or RoomStatus.SongSummary or RoomStatus.RoundSummary)
        {
            SongsPlayed = Math.Max(SongsPlayed, Math.Max(1, CurrentRoundNumber));
        }
    }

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
        SongsPlayed++;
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

    public void CompleteActiveSong(RoomStatus targetStatus, DateTimeOffset? summaryEnteredAtUtc, bool countAsPlayedSong = true)
    {
        if (targetStatus is not (RoomStatus.SongSummary or RoomStatus.RoundSummary or RoomStatus.Finished))
        {
            throw new ArgumentOutOfRangeException(nameof(targetStatus), targetStatus, "Active song must end in a summary or finished status.");
        }

        TransitionTo(targetStatus, "complete active song");
        if (countAsPlayedSong && SongsPlayed < Math.Max(1, CurrentRoundNumber))
        {
            SongsPlayed = Math.Max(SongsPlayed + 1, CurrentRoundNumber);
        }
        RoundEndDispatched = true;
        RoundSummaryEnteredAtUtc = summaryEnteredAtUtc;
    }

    public void InitializeRevealProgress(DateTimeOffset nowUtc)
    {
        int totalSteps = ScoreCalculator.ComputeScoreboardRevealStepCount(PlayersBySessionId.Count);
        TotalRevealSteps = totalSteps;
        LastRevealStepAdvancedAtUtc = nowUtc;
        ShowJoinQrOverlay = false;

        if (totalSteps <= 1 || ScoreboardRevealIntervalMs <= 0)
        {
            RevealedStepIndex = totalSteps;
            ScoreboardRevealCompleted = true;
            ScoreboardRevealCompletedAtUtc = nowUtc;
        }
        else
        {
            RevealedStepIndex = 1;
            ScoreboardRevealCompleted = false;
            ScoreboardRevealCompletedAtUtc = null;
        }
    }

    public void CompleteSummaryOnShrink(RoomStatus targetStatus, DateTimeOffset? summaryEnteredAtUtc)
    {
        if (targetStatus is not (RoomStatus.RoundSummary or RoomStatus.Finished))
        {
            throw new ArgumentOutOfRangeException(nameof(targetStatus), targetStatus, "Summary shrink must end in RoundSummary or Finished.");
        }

        TransitionTo(targetStatus, "finalize summary on queue shrink");
        RoundSummaryEnteredAtUtc = summaryEnteredAtUtc;
        InitializeRevealProgress(summaryEnteredAtUtc ?? LastActivityUtc);
    }

    public void FinishGame()
    {
        TransitionTo(RoomStatus.Finished, "finish game");
        PausedAtUtc = null;
        RoundEndDispatched = false;
        IsStartingRound = false;
        RoundSummaryEnteredAtUtc = null;
        IsAutoAdvancing = false;
        InitializeRevealProgress(LastActivityUtc);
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
        RevealedStepIndex = 0;
        TotalRevealSteps = 0;
        LastRevealStepAdvancedAtUtc = null;
        ScoreboardRevealCompleted = false;
        ScoreboardRevealCompletedAtUtc = null;
        ShowJoinQrOverlay = false;
        IsAutoAdvancing = false;
        LastSummaryDetails = null;

        RevealedIndices.Clear();
        RevealedArtistIndices.Clear();
        _currentTitleMaskChars = roundConfig.InitialTitleMask.ToCharArray();
        _currentArtistMaskChars = roundConfig.InitialArtistMask.ToCharArray();
        SolvedTitlePlayers.Clear();
        SolvedArtistPlayers.Clear();
        WrongGuessLastAttemptUtc.Clear();
        GuessAttemptsBySessionId.Clear();
        PassedSessionIds.Clear();

        foreach (RoomPlayerState player in PlayersBySessionId.Values)
        {
            player.CurrentSongScore = 0;
            player.LastSongPoints = null;
            if (startingNewGameRound)
            {
                player.CurrentRoundScore = 0;
            }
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

    public bool HasPlayerReachedMaxGuesses(string normalizedPlayerSessionId) =>
        Options.Matching.MaxGuessesPerSong is int max &&
        max > 0 &&
        GuessAttemptsBySessionId.GetValueOrDefault(normalizedPlayerSessionId, 0) >= max;

    public bool HasPlayerPassed(string normalizedPlayerSessionId) =>
        PassedSessionIds.Contains(normalizedPlayerSessionId);

    public bool IsPlayerDoneWithCurrentSong(string normalizedPlayerSessionId)
    {
        if (HasPlayerReachedMaxGuesses(normalizedPlayerSessionId) ||
            HasPlayerPassed(normalizedPlayerSessionId))
        {
            return true;
        }

        bool solvedTitle = SolvedTitlePlayers.ContainsKey(normalizedPlayerSessionId);
        bool solvedArtist = SolvedArtistPlayers.ContainsKey(normalizedPlayerSessionId);
        return Options.Matching.RequiredTargets switch
        {
            RequiredTargets.TitleOnly => solvedTitle,
            RequiredTargets.ArtistOnly => solvedArtist,
            RequiredTargets.TitleOrArtist => solvedTitle || solvedArtist,
            _ => solvedTitle && solvedArtist
        };
    }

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
        int configuredCooldownMs = Math.Max(0, Options.Matching.WrongGuessCooldownMs);
        if (configuredCooldownMs == 0 ||
            !WrongGuessLastAttemptUtc.TryGetValue(normalizedPlayerSessionId, out DateTimeOffset lastAttemptUtc))
        {
            return 0;
        }

        double elapsedMs = (nowUtc - lastAttemptUtc).TotalMilliseconds;
        int remainingMs = configuredCooldownMs - (int)Math.Floor(elapsedMs);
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
            if (!IsPlayerDoneWithCurrentSong(player.PlayerSessionId))
            {
                return false;
            }
        }

        return activeCount > 0;
    }

    public bool ShouldEndSongEarly()
    {
        EndSongEarlyMode mode = Options.Pacing.EndSongEarlyMode;
        if (mode == EndSongEarlyMode.Off)
        {
            return false;
        }

        if (mode == EndSongEarlyMode.AllSolved)
        {
            return HaveAllActivePlayersSolved();
        }

        int activeCount = 0;
        int doneCount = 0;
        foreach (RoomPlayerState player in PlayersBySessionId.Values)
        {
            if (!player.IsConnected)
            {
                continue;
            }

            activeCount++;
            if (IsPlayerDoneWithCurrentSong(player.PlayerSessionId))
            {
                doneCount++;
            }
        }

        if (activeCount == 0)
        {
            return false;
        }

        int threshold = Math.Max(1, Options.Pacing.EndSongEarlyThreshold);
        return mode switch
        {
            EndSongEarlyMode.PercentSolved => doneCount * 100 >= activeCount * Math.Clamp(threshold, 1, 100),
            EndSongEarlyMode.FirstNSolvers => doneCount >= threshold,
            _ => false
        };
    }
}
