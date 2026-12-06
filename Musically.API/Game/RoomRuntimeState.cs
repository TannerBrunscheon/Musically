using Musically.API.Contracts;

namespace Musically.API.Game;

/// <summary>
/// Immutable configuration for a single trivia round.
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
    CombinedRevealSchedule Schedule);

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
    public int? LastRoundPoints { get; set; }
    public bool IsConnected { get; set; }
    public DateTimeOffset LastSeenUtc { get; set; }
    public HashSet<string> ConnectionIds { get; } = new(StringComparer.Ordinal);

    public bool IsRegistered => UserId.HasValue;

    public PlayerSummaryDto ToSummaryDto() =>
        new(PublicPlayerId, DisplayName, TotalScore, LastRoundPoints, IsRegistered);
}

/// <summary>
/// Recorded solve metadata for the current round.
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
        int totalRounds)
    {
        RoomCode = roomCode;
        HostUserId = hostUserId;
        HostName = hostName;
        HostTokenHash = hostTokenHash;
        TotalRounds = totalRounds;
        CreatedAtUtc = DateTimeOffset.UtcNow;
        LastHeartbeatPersistedUtc = CreatedAtUtc;
    }

    /// <summary>
    /// Dedicated per-room mutual exclusion lock guarding all mutable room &amp; round state.
    /// </summary>
    public SemaphoreSlim SyncLock { get; } = new(1, 1);

    public string RoomCode { get; }
    public Guid HostUserId { get; internal set; }
    public string HostName { get; }
    public string HostTokenHash { get; set; }
    public int TotalRounds { get; }
    public string ProviderType { get; set; } = "local";
    public string? ExternalPlaylistId { get; set; }
    public IReadOnlyList<Guid>? PlaylistTrackIds { get; set; }
    public DateTimeOffset CreatedAtUtc { get; }

    public RoomStatus Status { get; set; } = RoomStatus.Lobby;
    public int CurrentRoundNumber { get; set; }
    public RoomRoundConfig? CurrentRound { get; set; }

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
    public DateTimeOffset? RoundSummaryEnteredAtUtc { get; set; }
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
    public HashSet<string> HostConnectionIds { get; } = new(StringComparer.Ordinal);

    public string? GetCurrentMask() => GetCurrentTitleMask();

    public string? GetCurrentTitleMask() =>
        CurrentRound is null
            ? null
            : new string(_currentTitleMaskChars.Length > 0 ? _currentTitleMaskChars : _emptyMask);

    public string? GetCurrentArtistMask() =>
        CurrentRound is null
            ? null
            : new string(_currentArtistMaskChars.Length > 0 ? _currentArtistMaskChars : _emptyMask);

    public void InitializeRoundState(RoomRoundConfig roundConfig, RoomStatus initialStatus)
    {
        CurrentRound = roundConfig;
        CurrentRoundNumber = roundConfig.RoundNumber;
        Status = initialStatus;
        StartedAtUtc = null;
        PausedAtUtc = null;
        PausedDurationMs = 0;
        DriftAdjustmentMs = 0;
        LastKnownAudioOffsetMs = 0;
        LastHostHeartbeatUtc = null;
        HostDisconnectedAtUtc = null;
        RoundEndDispatched = false;
        RoundSummaryEnteredAtUtc = null;
        IsAutoAdvancing = false;

        RevealedIndices.Clear();
        RevealedArtistIndices.Clear();
        _currentTitleMaskChars = roundConfig.InitialTitleMask.ToCharArray();
        _currentArtistMaskChars = roundConfig.InitialArtistMask.ToCharArray();
        SolvedTitlePlayers.Clear();
        SolvedArtistPlayers.Clear();
        WrongGuessLastAttemptUtc.Clear();

        foreach (RoomPlayerState player in PlayersBySessionId.Values)
        {
            player.LastRoundPoints = null;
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

    public RoomSyncSnapshotDto BuildSyncSnapshot(
        string? callerPlayerSessionId,
        bool includeHostPlayback,
        DateTimeOffset? nowUtc = null,
        IReadOnlyList<PlayerSummaryDto>? fallbackTopPlayers = null)
    {
        RoomRoundConfig? round = CurrentRound;
        DateTimeOffset effectiveNow = nowUtc ?? DateTimeOffset.UtcNow;
        int elapsedMs = round is null ? 0 : ComputeEffectiveElapsedMs(effectiveNow);
        if (round is not null && Status == RoomStatus.RoundSummary)
        {
            elapsedMs = round.DurationMs;
        }

        bool hasSolvedTitle = false;
        bool hasSolvedArtist = false;
        int callerTotalScore = 0;
        if (!string.IsNullOrEmpty(callerPlayerSessionId))
        {
            hasSolvedTitle = SolvedTitlePlayers.ContainsKey(callerPlayerSessionId);
            hasSolvedArtist = SolvedArtistPlayers.ContainsKey(callerPlayerSessionId);
            if (PlayersBySessionId.TryGetValue(callerPlayerSessionId, out RoomPlayerState? callerState))
            {
                callerTotalScore = callerState.TotalScore;
            }
        }

        IReadOnlyList<PlayerSummaryDto> topPlayers = PlayersBySessionId.Count > 0 || fallbackTopPlayers is null
            ? BuildTopLeaderboard()
            : fallbackTopPlayers;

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
            topPlayers);
    }

    public void Dispose() => SyncLock.Dispose();
}
