namespace Musically.API.Contracts;

[GenerateSerializer]
public sealed record QueuedSongSlotDto(
    [property: Id(0)] int SongNumber,
    [property: Id(1)] Guid TrackId,
    [property: Id(2)] string CleanTitle,
    [property: Id(3)] string ArtistName,
    [property: Id(4)] string? AlbumArtUrl,
    [property: Id(5)] string Status);

[GenerateSerializer]
public sealed record RoundQueueGroupDto(
    [property: Id(0)] int GameRoundNumber,
    [property: Id(1)] string ProviderType,
    [property: Id(2)] string? ExternalPlaylistId,
    [property: Id(3)] string? PlaylistName,
    [property: Id(4)] int ConfiguredSongsCount,
    [property: Id(5)] int EffectiveSongsCount,
    [property: Id(6)] bool IsCappedToPlaylist,
    [property: Id(7)] bool IsStarted,
    [property: Id(8)] bool IsCompleted,
    [property: Id(9)] IReadOnlyList<QueuedSongSlotDto> Songs,
    [property: Id(10)] int RemainingPoolTracksCount = 0,
    [property: Id(11)] bool IsThemeRound = false,
    [property: Id(12)] string? SecretThemeAnswer = null,
    [property: Id(13)] ThemeRevealTiming? ThemeRevealTimingOverride = null,
    [property: Id(14)] ThemeRewardType? ThemeRewardTypeOverride = null,
    [property: Id(15)] int? SongDurationSecondsOverride = null);

[GenerateSerializer]
public sealed record RoomQueueDto(
    [property: Id(0)] string RoomCode,
    [property: Id(1)] int CurrentGameRoundNumber,
    [property: Id(2)] int CurrentSongNumber,
    [property: Id(3)] IReadOnlyList<RoundQueueGroupDto> Rounds);

[GenerateSerializer]
public sealed record PlaylistTrackOptionDto(
    [property: Id(0)] Guid TrackId,
    [property: Id(1)] string CleanTitle,
    [property: Id(2)] string ArtistName,
    [property: Id(3)] string? AlbumArtUrl,
    [property: Id(4)] bool AlreadyQueuedInRound);

/// <summary>
/// Optional per-round playlist and song count configuration supplied by the host on CreateGameRoom.
/// </summary>
[GenerateSerializer]
public sealed record RoundConfigInputDto(
    [property: Id(0)] int RoundNumber,
    [property: Id(1)] string ProviderType = "local",
    [property: Id(2)] string? ExternalPlaylistId = null,
    [property: Id(3)] string? PlaylistName = null,
    [property: Id(4)] int? SongsPerRound = null,
    [property: Id(5)] bool IsThemeRound = false,
    [property: Id(6)] string? SecretThemeAnswer = null,
    [property: Id(7)] ThemeRevealTiming? ThemeRevealTimingOverride = null,
    [property: Id(8)] ThemeRewardType? ThemeRewardTypeOverride = null,
    [property: Id(9)] int? SongDurationSecondsOverride = null);

/// <summary>
/// Server-resolved round configuration including playlist short-cap status and progress.
/// </summary>
[GenerateSerializer]
public sealed record RoomRoundPlanDto(
    [property: Id(0)] int GameRoundNumber,
    [property: Id(1)] string ProviderType,
    [property: Id(2)] string? ExternalPlaylistId,
    [property: Id(3)] string? PlaylistName,
    [property: Id(4)] int ConfiguredSongsCount,
    [property: Id(5)] int EffectiveSongsCount,
    [property: Id(6)] bool IsCappedToPlaylist,
    [property: Id(7)] int PlayedSongsCount,
    [property: Id(8)] bool IsCompleted,
    [property: Id(9)] bool IsThemeRound = false,
    [property: Id(10)] string? SecretThemeAnswer = null,
    [property: Id(11)] ThemeRevealTiming? ThemeRevealTimingOverride = null,
    [property: Id(12)] ThemeRewardType? ThemeRewardTypeOverride = null,
    [property: Id(13)] int? SongDurationSecondsOverride = null);
