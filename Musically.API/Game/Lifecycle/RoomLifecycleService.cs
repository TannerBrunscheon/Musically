using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;
using Musically.API.Security;

namespace Musically.API.Game.Lifecycle;

/// <summary>
/// Manages room creation, host connection binding on creation, and game finish transitions
/// over <see cref="RoomRegistry"/>.
/// </summary>
public sealed class RoomLifecycleService(
    RoomRegistry registry,
    RoomBroadcaster broadcaster,
    IRoomCreationStore roomCreation,
    IRoomLifecycleStore roomLifecycle,
    ConnectionPresenceService presence,
    TimeProvider timeProvider,
    IMusicProviderRegistry? providerRegistry = null)
{
    public Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string connectionId,
        bool autoAdvance = false,
        int summaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs,
        string providerType = "local",
        string? externalPlaylistId = null,
        CancellationToken cancellationToken = default) =>
        CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            connectionId,
            autoAdvance,
            summaryDurationMs,
            providerType,
            externalPlaylistId,
            songsPerRound: 1,
            roundConfigs: null,
            scoringMode: ScoringMode.Absolute,
            cancellationToken);

    public async Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string connectionId,
        bool autoAdvance,
        int summaryDurationMs,
        string providerType,
        string? externalPlaylistId,
        int songsPerRound,
        IReadOnlyList<RoundConfigInputDto>? roundConfigs,
        ScoringMode scoringMode = ScoringMode.Absolute,
        CancellationToken cancellationToken = default,
        bool endSongEarlyEnabled = true,
        int scoreboardRevealIntervalMs = ScoreCalculator.DefaultRevealStepIntervalMs)
    {
        int clampedRounds = GameGroupNames.ClampTotalRounds(totalRounds);
        int clampedSongsPerRound = GameGroupNames.ClampSongsPerRound(songsPerRound);
        int clampedSummaryDurationMs = RoomRuntimeState.ClampSummaryDurationMs(summaryDurationMs);
        int validatedRevealIntervalMs = ScoreCalculator.ValidateRevealStepIntervalMs(scoreboardRevealIntervalMs);

        BuiltRoomPlanResult built = await RoomCreationPlanner.BuildAsync(
            providerRegistry,
            hostUserId,
            clampedRounds,
            clampedSongsPerRound,
            clampedSummaryDurationMs,
            validatedRevealIntervalMs,
            autoAdvance,
            endSongEarlyEnabled,
            providerType,
            externalPlaylistId,
            roundConfigs,
            scoringMode,
            cancellationToken);

        CreateRoomResultDto result = await roomCreation.CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            registry.OwnerInstanceId,
            built.NormalizedDefaultProvider,
            built.NormalizedDefaultPlaylistId,
            built.PrimaryPlaylistTrackIds,
            built.HierarchyOptions,
            cancellationToken);

        string sanitizedHostName = RoomInputGuards.NormalizeDisplayName(hostName, "Host");
        string hostTokenHash = SecurityGuards.HashHostToken(result.HostToken);
        string displayToken = string.IsNullOrWhiteSpace(result.DisplayToken)
            ? SecurityGuards.GenerateHostToken()
            : result.DisplayToken;
        string displayTokenHash = SecurityGuards.HashHostToken(displayToken);
        if (string.IsNullOrWhiteSpace(result.DisplayToken))
        {
            await roomLifecycle.UpdateDisplayTokenHashAsync(result.RoomCode, displayTokenHash, cancellationToken);
            result = result with { DisplayToken = displayToken };
        }

        RoomRuntimeState state = RoomCreationPlanner.CreateRuntimeState(
            result.RoomCode,
            hostUserId,
            sanitizedHostName,
            hostTokenHash,
            clampedRounds,
            clampedSongsPerRound,
            scoringMode,
            displayToken,
            displayTokenHash,
            autoAdvance,
            clampedSummaryDurationMs,
            endSongEarlyEnabled,
            validatedRevealIntervalMs,
            built,
            timeProvider.GetUtcNow(),
            registry.EventSink);

        registry.Rooms[result.RoomCode] = state;
        await BindHostConnectionAsync(state, connectionId, cancellationToken);
        return result;
    }

    public Task FinishGameAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default) =>
        FinishGameCoreAsync(roomCode, hostUserId, hostToken, allowAutoAdvance: false, cancellationToken);

    internal async Task FinishGameCoreAsync(
        string roomCode,
        Guid hostUserId,
        string? hostToken,
        bool allowAutoAdvance,
        CancellationToken cancellationToken)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        FinishGameDispatch dispatch;

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            dispatch = LifecycleDecisions.DecideFinishGame(state, hostUserId, hostToken, allowAutoAdvance, timeProvider.GetUtcNow());
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting DB persistence and SignalR broadcasts.
        }

        await roomLifecycle.FinishRoomAsync(dispatch.RoomCode, cancellationToken);

        IGameClient clients = broadcaster.Room(dispatch.RoomCode);
        await clients.StageSummaryUpdated(dispatch.SummaryDetails);
        await clients.GameEnded(dispatch.TotalRounds, dispatch.FinalLeaderboard);
    }

    private async Task BindHostConnectionAsync(
        RoomRuntimeState state,
        string connectionId,
        CancellationToken cancellationToken)
    {
        await presence.UnbindIfChangedAsync(connectionId, state.RoomCode, ConnectionRole.Host, playerSessionId: null, cancellationToken);

        await using RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken);
        state.RecordAndApplyEvent(new HostJoinedEvent(state.HostUserId, state.HostTokenHash), timeProvider.GetUtcNow());
        state.HostConnectionIds.Add(connectionId);
        registry.Connections[connectionId] = new ConnectionBinding(state.RoomCode, ConnectionRole.Host, PlayerSessionId: null);
    }
}
