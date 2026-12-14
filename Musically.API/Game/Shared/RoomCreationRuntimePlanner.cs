using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;

namespace Musically.API.Game.Shared;

/// <summary>
/// [Layer 1] Pure in-memory room creation planner constructing initial <see cref="RoomRuntimeState"/> and <see cref="RoomCreatedEvent"/>.
/// </summary>
[EngineLayer(EngineTier.Lifecycle)]
internal static class RoomCreationRuntimePlanner
{
    public static RoomRuntimeState CreateRuntimeState(
        InitializeCreatedRoomRequest request,
        IRoomEventSink? eventSink = null) =>
        CreateRuntimeState(
            request.RoomCode,
            request.HostUserId,
            request.SanitizedHostName,
            request.HostTokenHash,
            request.ClampedRounds,
            request.ClampedSongsPerRound,
            request.ScoringMode,
            request.DisplayToken,
            request.DisplayTokenHash,
            request.AutoAdvance,
            request.ClampedSummaryDurationMs,
            request.EndSongEarlyEnabled,
            request.ValidatedRevealIntervalMs,
            request.NormalizedDefaultProvider,
            request.NormalizedDefaultPlaylistId,
            request.PrimaryPlaylistTrackIds,
            request.RoundPlans,
            request.AllResolvedSelectedTracks,
            request.CreatedAtUtc,
            eventSink);

    public static RoomRuntimeState CreateRuntimeState(
        string roomCode,
        Guid hostUserId,
        string sanitizedHostName,
        string hostTokenHash,
        int clampedRounds,
        int clampedSongsPerRound,
        ScoringMode scoringMode,
        string displayToken,
        string displayTokenHash,
        bool autoAdvance,
        int clampedSummaryDurationMs,
        bool endSongEarlyEnabled,
        int validatedRevealIntervalMs,
        string normalizedDefaultProvider,
        string? normalizedDefaultPlaylistId,
        IReadOnlyList<Guid>? primaryPlaylistTrackIds,
        IReadOnlyList<RoomRoundPlanSpec> roundPlans,
        IReadOnlyList<SelectedTrack>? allResolvedSelectedTracks,
        DateTimeOffset createdAtUtc,
        IRoomEventSink? eventSink = null)
    {
        RoomRuntimeState state = new(
            roomCode,
            hostUserId,
            sanitizedHostName,
            hostTokenHash,
            clampedRounds,
            clampedSongsPerRound,
            scoringMode,
            createdAtUtc);

        state.AttachEventSink(eventSink);

        RoomCreatedEvent createdEvent = new(
            hostUserId,
            sanitizedHostName,
            hostTokenHash,
            clampedRounds,
            clampedSongsPerRound,
            scoringMode,
            displayToken,
            displayTokenHash,
            normalizedDefaultProvider,
            normalizedDefaultPlaylistId,
            primaryPlaylistTrackIds,
            autoAdvance,
            clampedSummaryDurationMs,
            endSongEarlyEnabled,
            validatedRevealIntervalMs,
            roundPlans,
            allResolvedSelectedTracks);

        state.RecordAndApplyEvent(createdEvent, createdAtUtc);
        return state;
    }
}
