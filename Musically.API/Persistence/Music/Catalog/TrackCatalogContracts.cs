namespace Musically.API.Persistence.Music.Catalog;

public sealed record CreateTrackInput(
    string? ProviderType,
    string? ExternalTrackId,
    string? RawTitle,
    string? CleanTitle,
    string? ArtistName,
    string? AlbumArtUrl,
    string? AudioUrl,
    int StartOffsetMs = 0,
    int DurationMs = 60000,
    bool IsActive = true,
    int? ReleaseYear = null);

public sealed record UpdateTrackInput(
    string? RawTitle = null,
    string? CleanTitle = null,
    string? ArtistName = null,
    string? AlbumArtUrl = null,
    string? AudioUrl = null,
    int? StartOffsetMs = null,
    int? DurationMs = null,
    bool? IsActive = null,
    int? ReleaseYear = null);

public sealed record UpsertExternalTrackInput(
    string ProviderType,
    string ExternalTrackId,
    string RawTitle,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    int StartOffsetMs,
    int DurationMs,
    int? ReleaseYear = null);

public sealed record TrackValidationError(string ErrorCode, string Message);

public sealed record TrackNotFound(Guid TrackId);

public sealed record TrackConflict(string Message);

public sealed record DeletedTrackResult(Guid TrackId);
