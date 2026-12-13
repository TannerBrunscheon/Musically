namespace Musically.API.Persistence.Rooms;

public sealed record RoomRoundPlanSpec(
    int GameRoundNumber,
    string ProviderType,
    string? ExternalPlaylistId,
    string? PlaylistName,
    int ConfiguredSongsCount,
    int EffectiveSongsCount,
    bool IsCappedToPlaylist,
    IReadOnlyList<Guid>? PlaylistTrackIds,
    IReadOnlyList<Guid>? QueuedTrackIds = null);
