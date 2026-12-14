using Musically.API.Contracts;
using Musically.API.Music;

namespace Musically.API.Game.Engine;

/// <summary>
/// [Layer 0] Outcome from pre-checking cached display token state on <see cref="IRoomGrain"/> before external DB fallback.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record DisplayJoinCheckOutcome(
    [property: Id(0)] bool RequiresDbLoad);

/// <summary>
/// [Layer 0] Outcome from attempting an in-memory paginated display roster read on <see cref="IRoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record DisplayPlayersPageOutcome(
    [property: Id(0)] bool ServedFromGrain,
    [property: Id(1)] RoomPlayersPageDto? Page = null);

/// <summary>
/// [Layer 0] Orleans-serializable request carrying pre-resolved playlist tracks from <c>RoundQueueService</c> into <see cref="IRoomGrain"/>.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record CommitUpdatedPlaylistRequest(
    [property: Id(0)] Guid HostUserId,
    [property: Id(1)] string HostToken,
    [property: Id(2)] int GameRoundNumber,
    [property: Id(3)] string ProviderType,
    [property: Id(4)] string? ExternalPlaylistId,
    [property: Id(5)] string? PlaylistName,
    [property: Id(6)] IReadOnlyList<ResolvedMusicTrack> ResolvedTracks,
    [property: Id(7)] Guid[] DistinctIds);
