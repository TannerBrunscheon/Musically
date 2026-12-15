using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 3] Outcome from pre-checking cached display token state on <see cref="IRoomGrain"/> before external DB fallback.
/// </summary>
[EngineLayer(EngineTier.Host)]
[GenerateSerializer]
public sealed record DisplayJoinCheckOutcome(
    [property: Id(0)] bool RequiresDbLoad);

/// <summary>
/// [Layer 3] Outcome from attempting an in-memory paginated display roster read on <see cref="IRoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Host)]
[GenerateSerializer]
public sealed record DisplayPlayersPageOutcome(
    [property: Id(0)] bool ServedFromGrain,
    [property: Id(1)] RoomPlayersPageDto? Page = null);

/// <summary>
/// [Layer 3] Orleans-serializable request carrying pre-resolved playlist tracks from <c>RoundQueueService</c> into <see cref="IRoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Host)]
[GenerateSerializer]
public sealed record CommitUpdatedPlaylistRequest(
    [property: Id(0)] Guid HostUserId,
    [property: Id(1)] string HostToken,
    [property: Id(2)] int GameRoundNumber,
    [property: Id(3)] string ProviderType,
    [property: Id(4)] string? ExternalPlaylistId,
    [property: Id(5)] string? PlaylistName,
    [property: Id(6)] IReadOnlyList<SelectedTrack> ResolvedTracks,
    [property: Id(7)] Guid[] DistinctIds);

/// <summary>
/// [Layer 3] Host-protection snapshot returned by <see cref="IRoomGrain.GetHostRoomActivityAsync"/>.
/// </summary>
[EngineLayer(EngineTier.Host)]
[GenerateSerializer]
public sealed record HostRoomActivityOutcome(
    [property: Id(0)] bool IsRecoverable,
    [property: Id(1)] RoomStatus Status,
    [property: Id(2)] bool HasLiveConnection);
