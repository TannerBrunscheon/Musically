using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Domain join result carrying initial room sync state and caller public identity.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
[GenerateSerializer]
public sealed record PlayerJoinResult(
    [property: Id(0)] RoomSyncSnapshotDto Snapshot,
    [property: Id(1)] int ActivePlayerCount,
    [property: Id(2)] IReadOnlyList<PlayerSummaryDto> TopPlayers,
    [property: Id(3)] Guid CallerPublicPlayerId,
    [property: Id(4)] RoomMusicSourceMetadata? MusicSource = null);
