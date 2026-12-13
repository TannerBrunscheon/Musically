using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Hubs;

namespace Musically.API.Game.Lifecycle;

public sealed record ClaimedPlayerUpdated(
    string RoomCode,
    int ActivePlayerCount,
    IReadOnlyList<PlayerSummaryDto> TopPlayers);

public sealed record ClaimedPlayerNoOp;

public union LinkClaimedPlayerOutcome(ClaimedPlayerUpdated, ClaimedPlayerNoOp);

public sealed record FinishGameDispatch(
    string RoomCode,
    int TotalRounds,
    SummaryDetailsDto SummaryDetails,
    IReadOnlyList<PlayerSummaryDto> FinalLeaderboard);

public sealed record DisconnectedHostOrDisplay;

public sealed record DisconnectedPlayerPresence(
    string RoomCode,
    string PlayerSessionId,
    int ActivePlayerCount,
    IReadOnlyList<PlayerSummaryDto> TopPlayers);

public union DisconnectOutcome(DisconnectedHostOrDisplay, DisconnectedPlayerPresence);

internal static class LifecycleDecisions
{
    public static LinkClaimedPlayerOutcome DecideLinkClaimedPlayer(
        RoomRuntimeState state,
        string normalizedSid,
        Guid userId)
    {
        if (state.PlayersBySessionId.TryGetValue(normalizedSid, out RoomPlayerState? player))
        {
            Guid? previousUserId = player.UserId;
            player.UserId ??= userId;
            if (!previousUserId.HasValue && player.UserId.HasValue)
            {
                return new ClaimedPlayerUpdated(
                    state.RoomCode,
                    state.ActiveConnectedPlayerCount,
                    state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries));
            }
        }

        return new ClaimedPlayerNoOp();
    }

    public static FinishGameDispatch DecideFinishGame(
        RoomRuntimeState state,
        Guid hostUserId,
        string? hostToken,
        bool allowAutoAdvance)
    {
        if (!allowAutoAdvance)
        {
            HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken!);
            if (state.IsStartingRound || state.IsAutoAdvancing)
            {
                throw new InvalidOperationException("Round transition is already in progress.");
            }
        }

        if (state.Status is not (RoomStatus.SongSummary or RoomStatus.RoundSummary))
        {
            throw new InvalidOperationException($"Cannot finish game while room status is {state.Status}.");
        }

        if (state.CurrentGameRoundNumber > 0)
        {
            state.FinalizeRoundScores(state.CurrentGameRoundNumber, markCompleted: true);
        }

        state.Status = RoomStatus.Finished;
        state.RoundSummaryEnteredAtUtc = null;
        state.ScoreboardRevealCompleted = false;
        state.ScoreboardRevealCompletedAtUtc = null;
        state.IsAutoAdvancing = false;

        (SummaryDetailsDto summaryDetails, _) = state.BuildDualScoreboards(SummaryKind.Game, RoomStatus.Finished, state.CurrentRound);
        state.LastSummaryDetails = summaryDetails;
        IReadOnlyList<PlayerSummaryDto> finalLeaderboard = state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries);

        return new FinishGameDispatch(state.RoomCode, state.TotalRounds, summaryDetails, finalLeaderboard);
    }

    public static DisconnectOutcome DecideDisconnect(
        RoomRuntimeState state,
        ConnectionBinding binding,
        string connectionId,
        DateTimeOffset nowUtc)
    {
        if (binding.Role == ConnectionRole.Host)
        {
            state.HostConnectionIds.Remove(connectionId);
            if (state.HostConnectionIds.Count == 0 && state.Status == RoomStatus.Playing)
            {
                state.HostDisconnectedAtUtc ??= nowUtc;
            }

            return new DisconnectedHostOrDisplay();
        }

        if (binding.Role == ConnectionRole.Display)
        {
            state.DisplayConnectionIds.Remove(connectionId);
            return new DisconnectedHostOrDisplay();
        }

        if (binding.PlayerSessionId is not null &&
            state.PlayersBySessionId.TryGetValue(binding.PlayerSessionId, out RoomPlayerState? player))
        {
            player.ConnectionIds.Remove(connectionId);
            if (player.ConnectionIds.Count == 0)
            {
                player.IsConnected = false;
                player.LastSeenUtc = nowUtc;
                return new DisconnectedPlayerPresence(
                    binding.RoomCode,
                    player.PlayerSessionId,
                    state.ActiveConnectedPlayerCount,
                    state.BuildTopLeaderboard(GameGroupNames.MaxLeaderboardEntries));
            }
        }

        return new DisconnectedHostOrDisplay();
    }
}
