using Musically.API.Contracts;
using Musically.API.Hubs;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;

namespace Musically.API.Game;

/// <summary>
/// Immutable configuration for a single played song challenge within a Round.
/// </summary>
public sealed record RoomRoundConfig(
    Guid RoundId,
    int RoundNumber,
    Guid TrackId,
    string ProviderType,
    string PlaybackUri,
    string RawTitle,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    int StartOffsetMs,
    int DurationMs,
    int RevealSeed,
    string InitialTitleMask,
    string InitialArtistMask,
    CombinedRevealSchedule Schedule,
    int GameRoundNumber = 1,
    int SongNumber = 1);

/// <summary>
/// Mutable plan state for one Game Round (may bind its own music provider/playlist and capped song count).
/// </summary>
public sealed class RoomRoundPlanState
{
    public required int GameRoundNumber { get; init; }
    public string ProviderType { get; set; } = "local";
    public string? ExternalPlaylistId { get; set; }
    public string? PlaylistName { get; set; }
    public IReadOnlyList<Guid>? PlaylistTrackIds { get; set; }
    public List<Guid> QueuedTrackIds { get; set; } = [];
    public int ConfiguredSongsCount { get; set; } = 1;
    public int EffectiveSongsCount { get; set; } = 1;
    public bool IsCappedToPlaylist { get; set; }
    public int PlayedSongsCount { get; set; }
    public bool IsCompleted { get; set; }

    public RoomRoundPlanSpec ToSpec() => new(
        GameRoundNumber,
        ProviderType,
        ExternalPlaylistId,
        PlaylistName,
        ConfiguredSongsCount,
        EffectiveSongsCount,
        IsCappedToPlaylist,
        PlaylistTrackIds,
        QueuedTrackIds.Count > 0 ? [.. QueuedTrackIds] : null);

    public RoomRoundPlanDto ToDto() => new(
        GameRoundNumber,
        ProviderType,
        ExternalPlaylistId,
        PlaylistName,
        ConfiguredSongsCount,
        EffectiveSongsCount,
        IsCappedToPlaylist,
        PlayedSongsCount,
        IsCompleted);
}

/// <summary>
/// Pure helper for materializing ordered per-round track queues from a round's playlist pool while
/// avoiding cross-round duplicates wherever the pool size permits.
/// </summary>
public static class RoomQueuePlanner
{
    public static List<Guid> MaterializeRoundQueue(
        IReadOnlyList<Guid> poolTrackIds,
        int targetCount,
        ISet<Guid>? usedAcrossRounds = null,
        Random? rng = null)
    {
        if (poolTrackIds is null || poolTrackIds.Count == 0 || targetCount <= 0)
        {
            return [];
        }

        Random random = rng ?? Random.Shared;
        List<Guid> distinctPool = poolTrackIds.Distinct().ToList();
        int desired = Math.Min(targetCount, distinctPool.Count);

        List<Guid> fresh = [];
        List<Guid> reused = [];
        foreach (Guid id in distinctPool)
        {
            if (usedAcrossRounds is not null && usedAcrossRounds.Contains(id))
            {
                reused.Add(id);
            }
            else
            {
                fresh.Add(id);
            }
        }

        Shuffle(fresh, random);
        Shuffle(reused, random);

        List<Guid> selected = new(desired);
        foreach (Guid id in fresh)
        {
            if (selected.Count >= desired)
            {
                break;
            }

            selected.Add(id);
        }

        foreach (Guid id in reused)
        {
            if (selected.Count >= desired)
            {
                break;
            }

            selected.Add(id);
        }

        if (usedAcrossRounds is not null)
        {
            foreach (Guid id in selected)
            {
                usedAcrossRounds.Add(id);
            }
        }

        return selected;
    }

    private static void Shuffle(List<Guid> items, Random rng)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int j = rng.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }
}

/// <summary>
/// Per-player mutable state within a room, keyed in memory by secret lowercase playerSessionId
/// while exposing only <see cref="PublicPlayerId"/> to clients.
/// </summary>
public sealed class RoomPlayerState
{
    public required string PlayerSessionId { get; init; }
    public required Guid PublicPlayerId { get; init; }
    public Guid? UserId { get; set; }
    public required string DisplayName { get; set; }
    public int TotalScore { get; set; }
    public int CurrentRoundScore { get; set; }
    public int CurrentSongScore { get; set; }
    public int? LastRoundPoints { get; set; }
    public int? LastSongPoints { get; set; }
    public bool IsConnected { get; set; }
    public DateTimeOffset LastSeenUtc { get; set; }
    public HashSet<string> ConnectionIds { get; } = new(StringComparer.Ordinal);
    public Dictionary<int, int> RoundScoresByRound { get; } = [];

    public bool IsRegistered => UserId.HasValue;

    public PlayerSummaryDto ToSummaryDto() =>
        new(PublicPlayerId, DisplayName, TotalScore, LastRoundPoints, IsRegistered);
}

/// <summary>
/// Recorded solve metadata for the current song challenge.
/// </summary>
public sealed record RoundSolveRecord(
    string PlayerSessionId,
    Guid PublicPlayerId,
    Guid? UserId,
    string DisplayName,
    int SolveTimeMs,
    int PointsAwarded,
    int AuthoritativeTotalScore,
    int RankInRound,
    DateTimeOffset SolvedAtUtc);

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

    public IReadOnlyList<PlayerSummaryDto> BuildTopLeaderboard(int maxEntries = 15) =>
        PlayersBySessionId.Values
            .OrderByDescending(p => p.TotalScore)
            .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.LastSeenUtc)
            .Take(maxEntries)
            .Select(p => p.ToSummaryDto())
            .ToArray();

    public RoomPlayersPageDto BuildConnectedPlayersPage(int page, int pageSize)
    {
        IReadOnlyList<PlayerSummaryDto> ordered = PlayersBySessionId.Values
            .Where(p => p.IsConnected)
            .OrderByDescending(p => p.TotalScore)
            .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.LastSeenUtc)
            .ThenBy(p => p.PublicPlayerId)
            .Select(p => p.ToSummaryDto())
            .ToArray();

        return RoomInputGuards.BuildPageFromSortedRoster(RoomCode, ordered, page, pageSize);
    }

    public IReadOnlyList<PlayerSummaryDto> BuildFullSongLeaderboard() =>
        PlayersBySessionId.Values
            .OrderByDescending(p => p.CurrentSongScore)
            .ThenByDescending(p => p.TotalScore)
            .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.LastSeenUtc)
            .Select(p => new PlayerSummaryDto(
                p.PublicPlayerId,
                p.DisplayName,
                p.CurrentSongScore,
                p.CurrentSongScore > 0 ? p.CurrentSongScore : null,
                p.IsRegistered))
            .ToArray();

    public IReadOnlyList<PlayerSummaryDto> BuildFullRoundLeaderboard(int gameRoundNumber) =>
        PlayersBySessionId.Values
            .Select(p =>
            {
                int roundScore = gameRoundNumber == CurrentGameRoundNumber
                    ? p.CurrentRoundScore
                    : p.RoundScoresByRound.GetValueOrDefault(gameRoundNumber, 0);
                int? delta = p.CurrentSongScore > 0 ? p.CurrentSongScore : null;
                return (Player: p, RoundScore: roundScore, Delta: delta);
            })
            .OrderByDescending(x => x.RoundScore)
            .ThenByDescending(x => x.Player.TotalScore)
            .ThenBy(x => x.Player.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Player.LastSeenUtc)
            .Select(x => new PlayerSummaryDto(
                x.Player.PublicPlayerId,
                x.Player.DisplayName,
                x.RoundScore,
                x.Delta,
                x.Player.IsRegistered))
            .ToArray();

    public IReadOnlyList<PlayerSummaryDto> BuildFullGameLeaderboard(int activeRoundNumber) =>
        PlayersBySessionId.Values
            .Select(p =>
            {
                int roundPts = activeRoundNumber > 0
                    ? (activeRoundNumber == CurrentGameRoundNumber
                        ? p.CurrentRoundScore
                        : p.RoundScoresByRound.GetValueOrDefault(activeRoundNumber, 0))
                    : 0;
                int gameContrib = roundPts;
                if (ScoringMode == ScoringMode.Relative && activeRoundNumber > 0)
                {
                    int maxRound = 0;
                    foreach (RoomPlayerState other in PlayersBySessionId.Values)
                    {
                        int otherPts = activeRoundNumber == CurrentGameRoundNumber
                            ? other.CurrentRoundScore
                            : other.RoundScoresByRound.GetValueOrDefault(activeRoundNumber, 0);
                        if (otherPts > maxRound)
                        {
                            maxRound = otherPts;
                        }
                    }

                    gameContrib = ScoreCalculator.CalculateRelativeGameScore(roundPts, maxRound);
                }

                return (Player: p, GameContrib: gameContrib);
            })
            .OrderByDescending(x => x.Player.TotalScore)
            .ThenByDescending(x => x.Player.CurrentRoundScore)
            .ThenBy(x => x.Player.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Player.LastSeenUtc)
            .Select(x => new PlayerSummaryDto(
                x.Player.PublicPlayerId,
                x.Player.DisplayName,
                x.Player.TotalScore,
                x.GameContrib > 0 ? x.GameContrib : null,
                x.Player.IsRegistered))
            .ToArray();

    public (SummaryDetailsDto Preview, RoomScoreboardsDto Full) BuildDualScoreboards(
        SummaryKind kind,
        RoomStatus targetStatus,
        RoomRoundConfig? song)
    {
        int activeRound = Math.Max(1, CurrentGameRoundNumber);
        int effectiveSongs = GetEffectiveSongsInRound(activeRound);
        string? playlistName = GetRoundPlan(activeRound)?.PlaylistName;

        string primaryTitle;
        string secondaryTitle;
        IReadOnlyList<PlayerSummaryDto> primaryFull;
        IReadOnlyList<PlayerSummaryDto> secondaryFull;

        if (kind == SummaryKind.Song)
        {
            primaryTitle = $"Song {Math.Max(1, CurrentSongNumber)} Results";
            secondaryTitle = $"Round {activeRound} Standings (Song {Math.Max(1, CurrentSongNumber)}/{effectiveSongs})";
            primaryFull = BuildFullSongLeaderboard();
            secondaryFull = BuildFullRoundLeaderboard(activeRound);
        }
        else if (kind == SummaryKind.Round)
        {
            primaryTitle = $"Round {activeRound} Final Results";
            secondaryTitle = $"Overall Game Standings (Round {activeRound}/{TotalRounds})";
            primaryFull = BuildFullRoundLeaderboard(activeRound);
            secondaryFull = BuildFullGameLeaderboard(activeRound);
        }
        else
        {
            primaryTitle = CurrentGameRoundNumber > 0
                ? $"Final Round Results (Round {activeRound})"
                : "Final Round Results";
            secondaryTitle = "Final Overall Game Standings";
            primaryFull = CurrentGameRoundNumber > 0 ? BuildFullRoundLeaderboard(activeRound) : BuildFullGameLeaderboard(0);
            secondaryFull = BuildFullGameLeaderboard(activeRound);
        }

        SummaryDetailsDto preview = new(
            song?.RoundId ?? Guid.Empty,
            kind,
            targetStatus,
            CurrentGameRoundNumber,
            TotalRounds,
            CurrentSongNumber,
            effectiveSongs,
            playlistName,
            ScoringMode,
            song?.CleanTitle ?? "Game Complete",
            song?.ArtistName ?? string.Empty,
            song?.AlbumArtUrl,
            primaryTitle,
            secondaryTitle,
            PlayersBySessionId.Count,
            primaryFull.Take(GameGroupNames.MaxSummaryPreviewEntries).ToArray(),
            secondaryFull.Take(GameGroupNames.MaxSummaryPreviewEntries).ToArray());

        RoomScoreboardsDto full = new(
            RoomCode,
            kind,
            CurrentGameRoundNumber,
            TotalRounds,
            CurrentSongNumber,
            effectiveSongs,
            ScoringMode,
            primaryTitle,
            secondaryTitle,
            primaryFull,
            secondaryFull);

        return (preview, full);
    }

    public RoomOptionsDto BuildRoomOptionsDto() =>
        new(
            ScoringMode,
            EndSongEarlyEnabled,
            AutoAdvanceEnabled,
            SummaryDurationMs,
            ScoreboardRevealIntervalMs);

    public RoomSyncSnapshotDto BuildSyncSnapshot(
        string? callerPlayerSessionId,
        bool includeHostPlayback,
        DateTimeOffset? nowUtc = null,
        IReadOnlyList<PlayerSummaryDto>? fallbackTopPlayers = null)
    {
        RoomRoundConfig? round = CurrentRound;
        DateTimeOffset effectiveNow = nowUtc ?? DateTimeOffset.UtcNow;
        int elapsedMs = round is null ? 0 : ComputeEffectiveElapsedMs(effectiveNow);
        if (round is not null && Status is RoomStatus.SongSummary or RoomStatus.RoundSummary or RoomStatus.Finished)
        {
            elapsedMs = round.DurationMs;
        }

        bool hasSolvedTitle = false;
        bool hasSolvedArtist = false;
        int callerTotalScore = 0;
        int callerRoundScore = 0;
        int callerSongScore = 0;
        if (!string.IsNullOrEmpty(callerPlayerSessionId))
        {
            hasSolvedTitle = SolvedTitlePlayers.ContainsKey(callerPlayerSessionId);
            hasSolvedArtist = SolvedArtistPlayers.ContainsKey(callerPlayerSessionId);
            if (PlayersBySessionId.TryGetValue(callerPlayerSessionId, out RoomPlayerState? callerState))
            {
                callerTotalScore = callerState.TotalScore;
                callerRoundScore = callerState.CurrentRoundScore;
                callerSongScore = callerState.CurrentSongScore;
            }
        }

        IReadOnlyList<PlayerSummaryDto> topPlayers = PlayersBySessionId.Count > 0 || fallbackTopPlayers is null
            ? BuildTopLeaderboard()
            : fallbackTopPlayers;

        int activeRound = Math.Max(0, CurrentGameRoundNumber);
        RoomRoundPlanState? activePlan = activeRound > 0 ? GetRoundPlan(activeRound) : null;
        int effectiveSongsInRound = activePlan?.EffectiveSongsCount ?? SongsPerRound;
        RoomRoundPlanDto[]? roundPlanDtos = RoundPlans.Count > 0
            ? RoundPlans.OrderBy(p => p.GameRoundNumber).Select(p => p.ToDto()).ToArray()
            : null;

        SummaryDetailsDto? summaryDetails = LastSummaryDetails;
        if (summaryDetails is null && Status is RoomStatus.SongSummary or RoomStatus.RoundSummary or RoomStatus.Finished)
        {
            SummaryKind fallbackKind = Status switch
            {
                RoomStatus.SongSummary => SummaryKind.Song,
                RoomStatus.RoundSummary => SummaryKind.Round,
                _ => SummaryKind.Game
            };
            (summaryDetails, _) = BuildDualScoreboards(fallbackKind, Status, round);
        }

        return new RoomSyncSnapshotDto(
            RoomCode,
            Status,
            CurrentRoundNumber,
            TotalRounds,
            round?.RoundId,
            GetCurrentTitleMask(),
            GetCurrentArtistMask(),
            elapsedMs,
            round?.DurationMs ?? 0,
            hasSolvedTitle,
            hasSolvedArtist,
            callerTotalScore,
            includeHostPlayback ? round?.ProviderType : null,
            includeHostPlayback ? round?.PlaybackUri : null,
            includeHostPlayback ? round?.StartOffsetMs : null,
            includeHostPlayback && round is not null ? LastKnownAudioOffsetMs : null,
            topPlayers,
            CurrentGameRoundNumber,
            SongsPerRound,
            CurrentSongNumber,
            effectiveSongsInRound,
            activePlan?.PlaylistName,
            ScoringMode,
            callerRoundScore,
            callerSongScore,
            roundPlanDtos,
            summaryDetails,
            includeHostPlayback ? BuildHostActiveSong() : null,
            ScoreboardRevealCompleted,
            BuildRoomOptionsDto());
    }

    public IReadOnlyList<PlayerScoreSnapshotRecord> FinalizeRoundScores(
        int gameRoundNumber,
        bool markCompleted)
    {
        if (markCompleted)
        {
            RoomRoundPlanState? plan = GetRoundPlan(gameRoundNumber);
            if (plan is not null)
            {
                plan.IsCompleted = true;
            }
        }

        foreach (RoomPlayerState player in PlayersBySessionId.Values)
        {
            player.RoundScoresByRound[gameRoundNumber] = player.CurrentRoundScore;
        }

        RecomputeAllGameScores();
        return BuildPlayerScoreSnapshots(gameRoundNumber);
    }

    public IReadOnlyList<PlayerScoreSnapshotRecord> BuildPlayerScoreSnapshots(int gameRoundNumber)
    {
        if (PlayersBySessionId.Count == 0)
        {
            return [];
        }

        int maxRoundScore = 0;
        if (ScoringMode == ScoringMode.Relative)
        {
            foreach (RoomPlayerState player in PlayersBySessionId.Values)
            {
                int roundScore = gameRoundNumber == CurrentGameRoundNumber
                    ? player.CurrentRoundScore
                    : player.RoundScoresByRound.GetValueOrDefault(gameRoundNumber, 0);
                if (roundScore > maxRoundScore)
                {
                    maxRoundScore = roundScore;
                }
            }
        }

        List<PlayerScoreSnapshotRecord> snapshots = new(PlayersBySessionId.Count);
        foreach (RoomPlayerState player in PlayersBySessionId.Values)
        {
            int roundScore = gameRoundNumber == CurrentGameRoundNumber
                ? player.CurrentRoundScore
                : player.RoundScoresByRound.GetValueOrDefault(gameRoundNumber, 0);
            int gamePointsAwarded = ScoringMode == ScoringMode.Relative
                ? ScoreCalculator.CalculateRelativeGameScore(roundScore, maxRoundScore)
                : roundScore;
            snapshots.Add(new PlayerScoreSnapshotRecord(
                player.PlayerSessionId,
                player.CurrentSongScore,
                roundScore,
                player.CurrentSongScore,
                player.TotalScore,
                gamePointsAwarded));
        }

        return snapshots;
    }

    public void Dispose() => SyncLock.Dispose();
}
