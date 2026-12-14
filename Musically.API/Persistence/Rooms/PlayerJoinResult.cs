using Musically.API.Game;
using Musically.API.Contracts;

namespace Musically.API.Persistence.Rooms;

[GenerateSerializer]
public sealed record PlayerJoinResult(
    [property: Id(0)] RoomSyncSnapshotDto Snapshot,
    [property: Id(1)] int ActivePlayerCount,
    [property: Id(2)] IReadOnlyList<PlayerSummaryDto> TopPlayers,
    [property: Id(3)] Guid CallerPublicPlayerId,
    [property: Id(4)] RoomMusicSourceMetadata? MusicSource = null);
