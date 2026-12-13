namespace Musically.API.Contracts;

public sealed record QueuedSongSlotDto(
    int SongNumber,
    Guid TrackId,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    string Status);

public sealed record RoundQueueGroupDto(
    int GameRoundNumber,
    string ProviderType,
    string? ExternalPlaylistId,
    string? PlaylistName,
    int ConfiguredSongsCount,
    int EffectiveSongsCount,
    bool IsCappedToPlaylist,
    bool IsStarted,
    bool IsCompleted,
    IReadOnlyList<QueuedSongSlotDto> Songs,
    int RemainingPoolTracksCount = 0);

public sealed record RoomQueueDto(
    string RoomCode,
    int CurrentGameRoundNumber,
    int CurrentSongNumber,
    IReadOnlyList<RoundQueueGroupDto> Rounds);

public sealed record PlaylistTrackOptionDto(
    Guid TrackId,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    bool AlreadyQueuedInRound);

/// <summary>
/// Optional per-round playlist and song count configuration supplied by the host on CreateRoom.
/// </summary>
public sealed record RoundConfigInputDto(
    int RoundNumber,
    string ProviderType = "local",
    string? ExternalPlaylistId = null,
    string? PlaylistName = null,
    int? SongsPerRound = null);

/// <summary>
/// Server-resolved round configuration including playlist short-cap status and progress.
/// </summary>
public sealed record RoomRoundPlanDto(
    int GameRoundNumber,
    string ProviderType,
    string? ExternalPlaylistId,
    string? PlaylistName,
    int ConfiguredSongsCount,
    int EffectiveSongsCount,
    bool IsCappedToPlaylist,
    int PlayedSongsCount,
    bool IsCompleted);
