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
    [property: Id(6)] RoomOptionsDto Options,
    [property: Id(7)] string DisplayToken,
    [property: Id(8)] string DisplayTokenHash,
    [property: Id(9)] string NormalizedDefaultProvider,
    [property: Id(10)] string? NormalizedDefaultPlaylistId,
    [property: Id(11)] IReadOnlyList<Guid>? PrimaryPlaylistTrackIds,
    [property: Id(12)] IReadOnlyList<RoomRoundPlanSpec> RoundPlans,
    [property: Id(13)] IReadOnlyList<SelectedTrack>? AllResolvedSelectedTracks,
    [property: Id(14)] DateTimeOffset CreatedAtUtc,
    [property: Id(15)] string HostConnectionId,
    [property: Id(16)] MatchEventSettingsDto? MatchSettings = null,
    [property: Id(17)] Guid? LeagueId = null,
    [property: Id(18)] string? LeagueName = null,
    [property: Id(19)] bool CountsTowardStandings = true);
