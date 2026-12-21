using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;

namespace Musically.API.Game.Shared;

/// <summary>
/// [Layer 1] Outcome payload emitted when a guest player session is claimed by an authenticated user.
/// </summary>
[EngineLayer(EngineTier.Shared)]
public sealed record ClaimedPlayerUpdated(
    string RoomCode,
    int ActivePlayerCount,
    IReadOnlyList<PlayerSummaryDto> TopPlayers);

/// <summary>
/// [Layer 1] Outcome payload when linking a guest session requires no state change.
/// </summary>
[EngineLayer(EngineTier.Shared)]
public sealed record ClaimedPlayerNoOp;

/// <summary>
/// [Layer 1] Discriminated union for linking a claimed guest player session.
/// </summary>
[EngineLayer(EngineTier.Shared)]
public union LinkClaimedPlayerOutcome(ClaimedPlayerUpdated, ClaimedPlayerNoOp);

/// <summary>
/// [Layer 1] Dispatch payload emitted when a host ends the game cleanly.
/// </summary>
[EngineLayer(EngineTier.Shared)]
public sealed record FinishGameDispatch(
    string RoomCode,
    int TotalRounds,
    SummaryDetailsDto SummaryDetails,
    IReadOnlyList<PlayerSummaryDto> FinalLeaderboard);

/// <summary>
/// [Layer 1] Disconnect outcome indicating a host or Stage display connection disconnected.
/// </summary>
[EngineLayer(EngineTier.Shared)]
public sealed record DisconnectedHostOrDisplay;

/// <summary>
/// [Layer 1] Disconnect outcome indicating a player disconnected and updating presence counts.
/// </summary>
[EngineLayer(EngineTier.Shared)]
public sealed record DisconnectedPlayerPresence(
    string RoomCode,
    string PlayerSessionId,
    int ActivePlayerCount,
    IReadOnlyList<PlayerSummaryDto> TopPlayers);

/// <summary>
/// [Layer 1] Discriminated union representing connection disconnect side effects.
/// </summary>
[EngineLayer(EngineTier.Shared)]
public union DisconnectOutcome(DisconnectedHostOrDisplay, DisconnectedPlayerPresence);

/// <summary>
/// [Layer 1] No-op inactivity evaluation outcome.
/// </summary>
[EngineLayer(EngineTier.Shared)]
public sealed record InactivityNoOp;

/// <summary>
/// [Layer 1] Inactivity outcome terminating an idle Lobby/Paused/Summary room cleanly.
/// </summary>
[EngineLayer(EngineTier.Shared)]
public sealed record InactivityFinishGame(FinishGameDispatch Dispatch);

/// <summary>
/// [Layer 1] Inactivity outcome skipping a timed-out Buffering song without advancing PlayedSongs count.
/// </summary>
[EngineLayer(EngineTier.Shared)]
public sealed record InactivitySkipBuffering(EndRoundTickAction SkipAction);

/// <summary>
/// [Layer 1] Discriminated union representing stage-aware inactivity evaluation outcomes.
/// </summary>
[EngineLayer(EngineTier.Shared)]
public union InactivityTimeoutOutcome(InactivityNoOp, InactivityFinishGame, InactivitySkipBuffering);

/// <summary>
/// [Layer 1] Configurable stage inactivity timeout windows evaluated by <see cref="LifecycleDecisions.EvaluateInactivityTimeout"/>.
/// </summary>
[EngineLayer(EngineTier.Shared, "Stage-aware room inactivity timeout settings")]
public sealed record RoomLifecycleTimeoutOptions(
    TimeSpan BufferingTimeout,
    TimeSpan PausedTimeout,
    TimeSpan SummaryTimeout,
    TimeSpan LobbyTimeout,
    TimeSpan CheckInterval)
{
    public static RoomLifecycleTimeoutOptions Default { get; } = new(
        BufferingTimeout: TimeSpan.FromMinutes(5),
        PausedTimeout: TimeSpan.FromHours(1),
        SummaryTimeout: TimeSpan.FromHours(1),
        LobbyTimeout: TimeSpan.FromHours(3),
        CheckInterval: TimeSpan.FromSeconds(15));
}

/// <summary>
/// [Layer 1] Shared pure decision evaluators for claiming guest sessions, finishing games, and handling disconnects.
/// </summary>
[EngineLayer(EngineTier.Shared, "Shared lifecycle membership & disconnect decisions")]
internal static class LifecycleDecisions
{
    public static PlayerJoinResult DecideJoinPlayer(
        RoomRuntimeState state,
        PlayerJoinDirectoryResult directoryResult,
        string normalizedPlayerSessionId,
        Guid? userId,
        string sanitizedName,
        string connectionId,
        DateTimeOffset nowUtc)
    {
        bool isExistingPlayer = state.PlayersBySessionId.ContainsKey(normalizedPlayerSessionId);
        if (state.MatchSettings.RequireRegisteredAccount && !userId.HasValue && !isExistingPlayer)
        {
            throw new InvalidOperationException("Sign in required to join this room.");
        }

        if (!state.IsLobby && state.Options.Pacing.LockRoomAfterStart && !isExistingPlayer)
        {
            throw new InvalidOperationException("Room is locked to new players after the game has started.");
        }

        bool duplicateInMemory = state.PlayersBySessionId.Values.Any(p =>
            !string.Equals(p.PlayerSessionId, normalizedPlayerSessionId, StringComparison.Ordinal) &&
            string.Equals(p.DisplayName, sanitizedName, StringComparison.OrdinalIgnoreCase));
        if (duplicateInMemory)
        {
            throw new InvalidOperationException($"Username '{sanitizedName}' is already taken in this room.");
        }

        state.RecordAndApplyEvent(
            new PlayerJoinedEvent(
                normalizedPlayerSessionId,
                directoryResult.CallerPublicPlayerId,
                userId,
                sanitizedName,
                directoryResult.CallerTotalScore),
            nowUtc);

        RoomPlayerState player = state.PlayersBySessionId[normalizedPlayerSessionId];
        player.ConnectionIds.Add(connectionId);

        RoomSyncSnapshotDto liveSnapshot = state.BuildSyncSnapshot(
            callerPlayerSessionId: normalizedPlayerSessionId,
            includeHostPlayback: false,
            nowUtc: nowUtc);

        int activeCount = Math.Max(state.ActiveConnectedPlayerCount(), directoryResult.ActivePlayerCount);
        return new PlayerJoinResult(
            liveSnapshot,
            activeCount,
            player.PublicPlayerId);
    }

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
                    state.ActiveConnectedPlayerCount(),
                    state.BuildTopLeaderboard(RoomDomainRules.MaxLeaderboardEntries));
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

        if (state.IsFinished)
        {
            throw new InvalidOperationException($"Cannot finish game while room status is {state.Status}.");
        }

        state.RecordAndApplyEvent(new GameFinishedEvent(hostUserId), nowUtc ?? DateTimeOffset.UtcNow);

        SummaryDetailsDto summaryDetails = state.LastSummaryDetails!;
        IReadOnlyList<PlayerSummaryDto> finalLeaderboard = state.BuildTopLeaderboard(RoomDomainRules.MaxLeaderboardEntries);

        return new FinishGameDispatch(state.RoomCode, state.TotalRounds, summaryDetails, finalLeaderboard);
    }

    public static DateTimeOffset ResolveInactivityBaselineUtc(RoomRuntimeState state)
    {
        if (state.HostConnectionIds.Count == 0 && state.LastHostConnectionLostUtc.HasValue)
        {
            return state.LastHostConnectionLostUtc.Value;
        }

        return state.Status == RoomStatus.Paused
            ? state.PausedAtUtc ?? state.LastActivityUtc
            : state.LastActivityUtc;
    }

    public static bool IsWithinHostProtectionWindow(
        RoomRuntimeState state,
        DateTimeOffset nowUtc,
        RoomLifecycleTimeoutOptions? options = null)
    {
        if (state.IsFinished)
        {
            return false;
        }

        if (state.HostConnectionIds.Count > 0)
        {
            return true;
        }

        RoomLifecycleTimeoutOptions effective = options ?? RoomLifecycleTimeoutOptions.Default;
        TimeSpan graceWindow = state.Status == RoomStatus.Lobby
            ? effective.LobbyTimeout
            : effective.PausedTimeout;

        return nowUtc - ResolveInactivityBaselineUtc(state) < graceWindow;
    }

    public static InactivityTimeoutOutcome EvaluateInactivityTimeout(
        RoomRuntimeState state,
        DateTimeOffset nowUtc,
        RoomLifecycleTimeoutOptions? options = null)
    {
        RoomLifecycleTimeoutOptions effective = options ?? RoomLifecycleTimeoutOptions.Default;
        if (state.IsFinished || state.IsPlaying)
        {
            return new InactivityNoOp();
        }

        if (state.Status == RoomStatus.Buffering)
        {
            if (nowUtc - state.LastActivityUtc < effective.BufferingTimeout)
            {
                return new InactivityNoOp();
            }

            if (state.CurrentRound is { } bufferingRound)
            {
                return new InactivitySkipBuffering(
                    RoundEndTransition.TransitionToRoundSummary(
                        state,
                        bufferingRound,
                        nowUtc,
                        countAsPlayedSong: false));
            }

            return new InactivityFinishGame(
                DecideFinishGame(state, state.HostUserId, hostToken: null, allowAutoAdvance: true, nowUtc));
        }

        TimeSpan? threshold = state.Status switch
        {
            RoomStatus.Paused => effective.PausedTimeout,
            RoomStatus.SongSummary or RoomStatus.RoundSummary => effective.SummaryTimeout,
            RoomStatus.Lobby => effective.LobbyTimeout,
            _ => null
        };

        if (threshold is null || nowUtc - ResolveInactivityBaselineUtc(state) < threshold.Value)
        {
            return new InactivityNoOp();
        }

        return new InactivityFinishGame(
            DecideFinishGame(state, state.HostUserId, hostToken: null, allowAutoAdvance: true, nowUtc));
    }

    public static DisconnectOutcome DecideDisconnect(
        RoomRuntimeState state,
        ConnectionRole role,
        string? playerSessionId,
        string connectionId,
        DateTimeOffset nowUtc)
    {
        if (role == ConnectionRole.Host)
        {
            state.HostConnectionIds.Remove(connectionId);
            bool lostLastHost = state.HostConnectionIds.Count == 0;
            bool enteredPlayingGrace = lostLastHost && state.IsPlaying;
            state.RecordAndApplyEvent(
                new HostOrDisplayDisconnectedEvent(
                    IsHost: true,
                    EnteredPlayingGrace: enteredPlayingGrace,
                    LostLastHostConnection: lostLastHost),
                nowUtc);

            return new DisconnectedHostOrDisplay();
        }

        if (role == ConnectionRole.Display)
        {
            state.DisplayConnectionIds.Remove(connectionId);
            state.RecordAndApplyEvent(
                new HostOrDisplayDisconnectedEvent(IsHost: false, EnteredPlayingGrace: false),
                nowUtc);
            return new DisconnectedHostOrDisplay();
        }

        if (playerSessionId is not null &&
            state.PlayersBySessionId.TryGetValue(playerSessionId, out RoomPlayerState? player))
        {
            player.ConnectionIds.Remove(connectionId);
            if (player.ConnectionIds.Count == 0)
            {
                state.RecordAndApplyEvent(new PlayerDisconnectedEvent(player.PlayerSessionId), nowUtc);
                return new DisconnectedPlayerPresence(
                    state.RoomCode,
                    player.PlayerSessionId,
                    state.ActiveConnectedPlayerCount(),
                    state.BuildTopLeaderboard(RoomDomainRules.MaxLeaderboardEntries));
            }
        }

        return new DisconnectedHostOrDisplay();
    }
}
