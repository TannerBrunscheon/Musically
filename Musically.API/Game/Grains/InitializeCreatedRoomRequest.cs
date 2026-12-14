using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 3] Orleans-serializable creation payload passed into <see cref="IRoomGrain.InitializeCreatedRoomAsync"/>.
/// </summary>
[EngineLayer(EngineTier.Host)]
[GenerateSerializer]
public sealed record InitializeCreatedRoomRequest(
    [property: Id(0)] string RoomCode,
    [property: Id(1)] Guid HostUserId,
    [property: Id(2)] string SanitizedHostName,
    [property: Id(3)] string HostTokenHash,
    [property: Id(4)] int ClampedRounds,
    [property: Id(5)] int ClampedSongsPerRound,
    [property: Id(6)] ScoringMode ScoringMode,
    [property: Id(7)] string DisplayToken,
    [property: Id(8)] string DisplayTokenHash,
    [property: Id(9)] bool AutoAdvance,
    [property: Id(10)] int ClampedSummaryDurationMs,
    [property: Id(11)] bool EndSongEarlyEnabled,
    [property: Id(12)] int ValidatedRevealIntervalMs,
    [property: Id(13)] string NormalizedDefaultProvider,
    [property: Id(14)] string? NormalizedDefaultPlaylistId,
    [property: Id(15)] IReadOnlyList<Guid>? PrimaryPlaylistTrackIds,
    [property: Id(16)] IReadOnlyList<RoomRoundPlanSpec> RoundPlans,
    [property: Id(17)] IReadOnlyList<SelectedTrack>? AllResolvedSelectedTracks,
    [property: Id(18)] DateTimeOffset CreatedAtUtc,
    [property: Id(19)] string HostConnectionId);
