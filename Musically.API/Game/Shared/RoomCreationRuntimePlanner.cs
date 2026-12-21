using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;

namespace Musically.API.Game.Shared;

/// <summary>
/// [Layer 1] Pure in-memory room creation planner constructing initial <see cref="RoomRuntimeState"/> and <see cref="RoomCreatedEvent"/>.
/// </summary>
[EngineLayer(EngineTier.Shared)]
internal static class RoomCreationRuntimePlanner
{
    public static RoomRuntimeState CreateRuntimeState(
        string roomCode,
        Guid hostUserId,
        string sanitizedHostName,
        string hostTokenHash,
        int clampedRounds,
        int clampedSongsPerRound,
        RoomOptionsDto options,
        string displayToken,
        string displayTokenHash,
        string normalizedDefaultProvider,
        string? normalizedDefaultPlaylistId,
        IReadOnlyList<Guid>? primaryPlaylistTrackIds,
        IReadOnlyList<RoomRoundPlanSpec> roundPlans,
        IReadOnlyList<SelectedTrack>? allResolvedSelectedTracks,
        DateTimeOffset createdAtUtc,
        IRoomEventSink? eventSink = null)
    {
        RoomOptionsDto normalizedOptions = RoomOptionsNormalizer.NormalizeOptions(options);
        RoomRuntimeState state = new(
            roomCode,
            hostUserId,
            sanitizedHostName,
            hostTokenHash,
            clampedRounds,
            clampedSongsPerRound,
            createdAtUtc: createdAtUtc,
            options: normalizedOptions);

        state.AttachEventSink(eventSink);

        RoomCreatedEvent createdEvent = new(
            hostUserId,
            sanitizedHostName,
            hostTokenHash,
            clampedRounds,
            clampedSongsPerRound,
            normalizedOptions,
            displayToken,
            displayTokenHash,
            normalizedDefaultProvider,
            normalizedDefaultPlaylistId,
            primaryPlaylistTrackIds,
            roundPlans,
            allResolvedSelectedTracks);

        state.RecordAndApplyEvent(createdEvent, createdAtUtc);
        state.RecordAndApplyEvent(new HostJoinedEvent(hostUserId, hostTokenHash), createdAtUtc);
        return state;
    }
}
