using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;
using Musically.API.Security;

namespace Musically.API.Game.Lifecycle;

/// <summary>
/// [Layer 1] Pre-grain coordinator for room creation (external track resolution + DB persistence)
/// and explicit game finish dispatch through <see cref="IRoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Lifecycle)]
public sealed class RoomLifecycleService(
    RoomRegistry registry,
    ActiveRoomRegistry activeRooms,
    IGrainFactory grains,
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

        await presence.UnbindIfChangedAsync(
            connectionId,
            result.RoomCode,
            ConnectionRole.Host,
            playerSessionId: null,
            cancellationToken);

        InitializeCreatedRoomRequest grainRequest = new(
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
            built.NormalizedDefaultProvider,
            built.NormalizedDefaultPlaylistId,
            built.PrimaryPlaylistTrackIds,
            built.RoundPlanStates.Select(p => p.ToSpec()).ToArray(),
            built.AllResolvedSelectedTracks,
            timeProvider.GetUtcNow(),
            connectionId);

        await grains.GetGrain<IRoomGrain>(result.RoomCode).InitializeCreatedRoomAsync(grainRequest);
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
        _ = cancellationToken;
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (!activeRooms.IsActive(normalizedCode) && !registry.Rooms.ContainsKey(normalizedCode))
        {
            throw new InvalidOperationException($"Room '{normalizedCode}' was not found.");
        }

        await grains.GetGrain<IRoomGrain>(normalizedCode).FinishGameAsync(hostUserId, hostToken, allowAutoAdvance);
    }
}
