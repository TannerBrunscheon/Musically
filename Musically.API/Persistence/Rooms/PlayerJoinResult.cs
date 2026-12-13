using Musically.API.Contracts;

namespace Musically.API.Persistence.Rooms;

public sealed record PlayerJoinResult(
    RoomSyncSnapshotDto Snapshot,
    int ActivePlayerCount,
    IReadOnlyList<PlayerSummaryDto> TopPlayers,
    Guid CallerPublicPlayerId,
    RoomMusicSourceMetadata? MusicSource = null);
