using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Hubs;
using Musically.API.Security;

namespace Musically.API.Game.Lifecycle;

/// <summary>
/// [Layer 1] Outcome payload emitted when a guest player session is claimed by an authenticated user.
/// </summary>
[EngineLayer(EngineTier.Lifecycle)]
public sealed record ClaimedPlayerUpdated(
    string RoomCode,
    int ActivePlayerCount,
    IReadOnlyList<PlayerSummaryDto> TopPlayers);

/// <summary>
/// [Layer 1] Outcome payload when linking a guest session requires no state change.
/// </summary>
[EngineLayer(EngineTier.Lifecycle)]
public sealed record ClaimedPlayerNoOp;

/// <summary>
/// [Layer 1] Discriminated union for linking a claimed guest player session.
/// </summary>
[EngineLayer(EngineTier.Lifecycle)]
public union LinkClaimedPlayerOutcome(ClaimedPlayerUpdated, ClaimedPlayerNoOp);

/// <summary>
/// [Layer 1] Dispatch payload emitted when a host ends the game cleanly.
/// </summary>
[EngineLayer(EngineTier.Lifecycle)]
public sealed record FinishGameDispatch(
    string RoomCode,
    int TotalRounds,
    SummaryDetailsDto SummaryDetails,
    IReadOnlyList<PlayerSummaryDto> FinalLeaderboard);

/// <summary>
/// [Layer 1] Disconnect outcome indicating a host or Stage display connection disconnected.
/// </summary>
[EngineLayer(EngineTier.Lifecycle)]
public sealed record DisconnectedHostOrDisplay;

/// <summary>
/// [Layer 1] Disconnect outcome indicating a player disconnected and updating presence counts.
/// </summary>
[EngineLayer(EngineTier.Lifecycle)]
public sealed record DisconnectedPlayerPresence(
    string RoomCode,
    string PlayerSessionId,
    int ActivePlayerCount,
    IReadOnlyList<PlayerSummaryDto> TopPlayers);

/// <summary>
/// [Layer 1] Discriminated union representing connection disconnect side effects.
/// </summary>
[EngineLayer(EngineTier.Lifecycle)]
public union DisconnectOutcome(DisconnectedHostOrDisplay, DisconnectedPlayerPresence);

/// <summary>
/// [Layer 1] Pure decision evaluators for claiming guest sessions, finishing games, and handling disconnects.
/// </summary>
[EngineLayer(EngineTier.Lifecycle, "Pure lifecycle membership & disconnect decisions")]
internal static class LifecycleDecisions
{
    public static LinkClaimedPlayerOutcome DecideLinkClaimedPlayer(
        RoomRuntimeState state,
        string normalizedSid,
        Guid userId,
        DateTimeOffset? nowUtc = null)
    {
        if (state.PlayersBySessionId.TryGetValue(normalizedSid, out RoomPlayerState? player) &&
            !player.UserId.HasValue)
        {
            state.RecordAndApplyEvent(new PlayerClaimedEvent(normalizedSid, userId), nowUtc ?? DateTimeOffset.UtcNow);
            if (player.UserId.HasValue)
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
        bool allowAutoAdvance,
        DateTimeOffset? nowUtc = null)
    {
        if (!allowAutoAdvance)
        {
            HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken!);
            if (state.IsStartingRound || state.IsAutoAdvancing)
            {
                throw new InvalidOperationException("Round transition is already in progress.");
            }
        }

        if (!state.IsSummaryPhase)
        {
            throw new InvalidOperationException($"Cannot finish game while room status is {state.Status}.");
        }

        state.RecordAndApplyEvent(new GameFinishedEvent(hostUserId), nowUtc ?? DateTimeOffset.UtcNow);

        SummaryDetailsDto summaryDetails = state.LastSummaryDetails!;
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
            bool enteredPlayingGrace = state.HostConnectionIds.Count == 0 && state.IsPlaying;
            state.RecordAndApplyEvent(
                new HostOrDisplayDisconnectedEvent(IsHost: true, EnteredPlayingGrace: enteredPlayingGrace),
                nowUtc);

            return new DisconnectedHostOrDisplay();
        }

        if (binding.Role == ConnectionRole.Display)
        {
            state.DisplayConnectionIds.Remove(connectionId);
            state.RecordAndApplyEvent(
                new HostOrDisplayDisconnectedEvent(IsHost: false, EnteredPlayingGrace: false),
                nowUtc);
            return new DisconnectedHostOrDisplay();
        }

        if (binding.PlayerSessionId is not null &&
            state.PlayersBySessionId.TryGetValue(binding.PlayerSessionId, out RoomPlayerState? player))
        {
            player.ConnectionIds.Remove(connectionId);
            if (player.ConnectionIds.Count == 0)
            {
                state.RecordAndApplyEvent(new PlayerDisconnectedEvent(player.PlayerSessionId), nowUtc);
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
