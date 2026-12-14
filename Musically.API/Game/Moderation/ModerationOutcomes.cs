using System.Collections.Concurrent;
using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Hubs;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Moderation;

/// <summary>
/// [Layer 3] Dispatch payload produced when a host adjusts a player's score.
/// </summary>
[EngineLayer(EngineTier.Feature)]
public sealed record AdjustScoreDispatch(
    string RoomCode,
    ModerationPlayerDto UpdatedPlayer,
    ScoreAdjustmentPersistenceRequest PersistenceRequest,
    SummaryDetailsDto? UpdatedSummary,
    IReadOnlyList<PlayerSummaryDto> TopPlayers,
    int ActivePlayerCount);

/// <summary>
/// [Layer 3] Dispatch payload produced when a host kicks a player from the room.
/// </summary>
[EngineLayer(EngineTier.Feature)]
public sealed record KickPlayerDispatch(
    string RoomCode,
    KickPlayerPersistenceRequest PersistenceRequest,
    string[] EvictedConnectionIds,
    SummaryDetailsDto? UpdatedSummary,
    IReadOnlyList<PlayerSummaryDto> TopPlayers,
    int ActivePlayerCount);

/// <summary>
/// [Layer 3] Pure decision rules for moderation roster pagination, score overrides, and player kicks.
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure host moderation decisions")]
internal static class ModerationDecisions
{
    public static ModerationRosterPageDto BuildRosterPage(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        string? search,
        int page,
        int pageSize)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        int clampedPageSize = Math.Clamp(pageSize, 1, 50);
        string trimmedSearch = search?.Trim() ?? string.Empty;

        IEnumerable<RoomPlayerState> filtered = state.PlayersBySessionId.Values;
        if (!string.IsNullOrEmpty(trimmedSearch))
        {
            filtered = filtered.Where(p =>
                p.DisplayName.Contains(trimmedSearch, StringComparison.OrdinalIgnoreCase));
        }

        List<RoomPlayerState> sorted = filtered
            .OrderByDescending(p => p.TotalScore)
            .ThenByDescending(p => p.CurrentRoundScore)
            .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.LastSeenUtc)
            .ToList();

        int totalCount = sorted.Count;
        int totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)clampedPageSize));
        int clampedPage = Math.Clamp(page, 1, totalPages);
        int skip = (clampedPage - 1) * clampedPageSize;

        ModerationPlayerDto[] pageItems = sorted
            .Skip(skip)
            .Take(clampedPageSize)
            .Select(p => BuildModerationPlayerDto(state, p))
            .ToArray();

        return new ModerationRosterPageDto(
            state.RoomCode,
            state.CurrentGameRoundNumber,
            state.ScoringMode,
            totalCount,
            clampedPage,
            clampedPageSize,
            totalPages,
            pageItems);
    }

    public static AdjustScoreDispatch DecideAdjustScore(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid playerId,
        int gameRoundNumber,
        int deltaPoints,
        string? normalizedReason,
        DateTimeOffset? nowUtc = null)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        RoomPlayerState target = state.FindPlayerByPublicId(playerId)
            ?? throw new InvalidOperationException("Player was not found in this room.");

        if (state.CurrentGameRoundNumber <= 0 ||
            gameRoundNumber < 1 ||
            gameRoundNumber > state.CurrentGameRoundNumber)
        {
            throw new InvalidOperationException(
                $"Score adjustments are only allowed for started or current rounds (1..{Math.Max(1, state.CurrentGameRoundNumber)}).");
        }

        bool isActiveRound = gameRoundNumber == state.CurrentGameRoundNumber;
        bool isCompletedRound = gameRoundNumber < state.CurrentGameRoundNumber ||
            state.Status is RoomStatus.RoundSummary or RoomStatus.Finished;

        int previousRoundScore = isActiveRound
            ? target.CurrentRoundScore
            : target.RoundScoresByRound.GetValueOrDefault(gameRoundNumber, 0);
        int nextRoundScore = Math.Max(0, previousRoundScore + deltaPoints);
        bool persistRoundSummaryScores = isCompletedRound || state.ScoringMode == ScoringMode.Absolute;

        state.RecordAndApplyEvent(
            new ScoreAdjustedEvent(
                target.PublicPlayerId,
                target.PlayerSessionId,
                gameRoundNumber,
                deltaPoints,
                nextRoundScore,
                isActiveRound,
                persistRoundSummaryScores,
                normalizedReason,
                hostUserId),
            nowUtc ?? DateTimeOffset.UtcNow);

        SummaryDetailsDto? updatedSummary = state.IsSummaryOrFinishedPhase ? state.LastSummaryDetails : null;
        IReadOnlyList<PlayerSummaryDto> topPlayers = state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries);
        int activePlayerCount = state.ActiveConnectedPlayerCount;
        ModerationPlayerDto updatedPlayerDto = BuildModerationPlayerDto(state, target);

        IReadOnlyList<PlayerScoreSnapshotRecord> snapshots = state.BuildPlayerScoreSnapshots(gameRoundNumber);
        ScoreAdjustmentPersistenceRequest persistenceRequest = new(
            state.RoomCode,
            target.PlayerSessionId,
            target.PublicPlayerId,
            gameRoundNumber,
            deltaPoints,
            nextRoundScore,
            normalizedReason,
            hostUserId,
            UpdateActiveRoundScore: isActiveRound,
            PersistRoundSummaryScores: persistRoundSummaryScores,
            AllPlayerScores: snapshots);

        return new AdjustScoreDispatch(
            state.RoomCode,
            updatedPlayerDto,
            persistenceRequest,
            updatedSummary,
            topPlayers,
            activePlayerCount);
    }

    public static KickPlayerDispatch DecideKickPlayer(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid playerId,
        string? normalizedReason,
        ConcurrentDictionary<string, ConnectionBinding> connections,
        DateTimeOffset? nowUtc = null)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        RoomPlayerState target = state.FindPlayerByPublicId(playerId)
            ?? throw new InvalidOperationException("Player was not found in this room.");

        string targetSid = target.PlayerSessionId;
        Guid targetPublicPlayerId = target.PublicPlayerId;
        Guid? targetUserId = target.UserId;
        string targetDisplayName = target.DisplayName;
        string[] evictedConnectionIds = target.ConnectionIds.ToArray();

        state.RecordAndApplyEvent(
            new PlayerKickedEvent(
                targetSid,
                targetPublicPlayerId,
                targetUserId,
                targetDisplayName,
                normalizedReason,
                hostUserId),
            nowUtc ?? DateTimeOffset.UtcNow);

        foreach (string connId in evictedConnectionIds)
        {
            connections.TryRemove(connId, out _);
        }

        SummaryDetailsDto? updatedSummary = state.IsSummaryOrFinishedPhase ? state.LastSummaryDetails : null;
        IReadOnlyList<PlayerSummaryDto> topPlayers = state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries);
        int activePlayerCount = state.ActiveConnectedPlayerCount;

        HashSet<int> completedRounds = [];
        foreach (RoomPlayerState remaining in state.PlayersBySessionId.Values)
        {
            foreach (int roundNumber in remaining.RoundScoresByRound.Keys)
            {
                completedRounds.Add(roundNumber);
            }
        }

        List<(int GameRoundNumber, PlayerScoreSnapshotRecord Snapshot)> remainingRoundSnapshots = [];
        foreach (int roundNumber in completedRounds.OrderBy(x => x))
        {
            foreach (PlayerScoreSnapshotRecord snap in state.BuildPlayerScoreSnapshots(roundNumber))
            {
                remainingRoundSnapshots.Add((roundNumber, snap));
            }
        }

        (string PlayerSessionId, int TotalScore)[] remainingTotals = state.PlayersBySessionId.Values
            .Select(p => (p.PlayerSessionId, p.TotalScore))
            .ToArray();

        KickPlayerPersistenceRequest persistenceRequest = new(
            state.RoomCode,
            targetSid,
            targetPublicPlayerId,
            targetUserId,
            targetDisplayName,
            hostUserId,
            normalizedReason,
            completedRounds.OrderBy(x => x).ToArray(),
            remainingRoundSnapshots,
            remainingTotals);

        return new KickPlayerDispatch(
            state.RoomCode,
            persistenceRequest,
            evictedConnectionIds,
            updatedSummary,
            topPlayers,
            activePlayerCount);
    }

    public static string? NormalizeReason(string? reason)
    {
        string? normalized = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        return normalized is { Length: > 200 } ? normalized[..200] : normalized;
    }

    private static ModerationPlayerDto BuildModerationPlayerDto(
        RoomRuntimeState state,
        RoomPlayerState player)
    {
        Dictionary<int, int> roundScores = new();
        foreach ((int roundNum, int score) in player.RoundScoresByRound)
        {
            roundScores[roundNum] = score;
        }

        if (state.CurrentGameRoundNumber > 0)
        {
            roundScores[state.CurrentGameRoundNumber] = player.CurrentRoundScore;
        }

        return new ModerationPlayerDto(
            player.PublicPlayerId,
            player.DisplayName,
            player.IsRegistered,
            player.IsConnected,
            player.CurrentSongScore,
            player.CurrentRoundScore,
            player.TotalScore,
            state.SolvedTitlePlayers.ContainsKey(player.PlayerSessionId),
            state.SolvedArtistPlayers.ContainsKey(player.PlayerSessionId),
            roundScores);
    }
}
