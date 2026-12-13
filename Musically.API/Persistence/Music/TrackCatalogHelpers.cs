using Musically.API.Game;
using Musically.API.Music;

namespace Musically.API.Persistence.Music;

internal static class TrackCatalogHelpers
{
    public static string SanitizeCleanTitle(string rawTitle, string? explicitCleanTitle)
    {
        string candidate = string.IsNullOrWhiteSpace(explicitCleanTitle)
            ? TitleSanitizer.Sanitize(rawTitle)
            : TitleSanitizer.Sanitize(explicitCleanTitle);

        return string.IsNullOrWhiteSpace(candidate) ? rawTitle.Trim() : candidate;
    }

    public static string NormalizeProvider(string? providerType) =>
        string.IsNullOrWhiteSpace(providerType) ? "local" : providerType.Trim().ToLowerInvariant();

    public static string NormalizeRequiredProvider(string providerType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(providerType);
        return providerType.Trim().ToLowerInvariant();
    }

    public static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    public static TrackValidationError? ValidateCreate(CreateTrackInput input)
    {
        if (string.IsNullOrWhiteSpace(input.RawTitle))
        {
            return new TrackValidationError("invalid_title", "rawTitle is required.");
        }

        if (string.IsNullOrWhiteSpace(input.ArtistName))
        {
            return new TrackValidationError("invalid_artist", "artistName is required.");
        }

        if (input.StartOffsetMs < 0)
        {
            return new TrackValidationError("invalid_start_offset", "startOffsetMs must be non-negative.");
        }

        if (input.DurationMs <= 0)
        {
            return new TrackValidationError("invalid_duration", "durationMs must be positive.");
        }

        string provider = NormalizeProvider(input.ProviderType);
        if (provider.Length > 64)
        {
            return new TrackValidationError("invalid_provider_type", "providerType is too long.");
        }

        return null;
    }

    public static TrackValidationError? ValidateUpdate(UpdateTrackInput input)
    {
        if (input.StartOffsetMs.HasValue && input.StartOffsetMs.Value < 0)
        {
            return new TrackValidationError("invalid_start_offset", "startOffsetMs must be non-negative.");
        }

        if (input.DurationMs.HasValue && input.DurationMs.Value <= 0)
        {
            return new TrackValidationError("invalid_duration", "durationMs must be positive.");
        }

        if (input.RawTitle is not null && string.IsNullOrWhiteSpace(input.RawTitle))
        {
            return new TrackValidationError("invalid_title", "rawTitle cannot be empty.");
        }

        if (input.ArtistName is not null && string.IsNullOrWhiteSpace(input.ArtistName))
        {
            return new TrackValidationError("invalid_artist", "artistName cannot be empty.");
        }

        return null;
    }

    public static ResolvedMusicTrack ToResolvedMusicTrack(CatalogTrackRecord track)
    {
        string playbackUri = !string.IsNullOrWhiteSpace(track.AudioUrl)
            ? track.AudioUrl
            : (!string.IsNullOrWhiteSpace(track.ExternalTrackId)
                ? track.ExternalTrackId
                : $"/media/{track.TrackId:D}");

        return new ResolvedMusicTrack(
            track.TrackId,
            track.ProviderType,
            track.ExternalTrackId,
            track.RawTitle,
            track.CleanTitle,
            track.ArtistName,
            track.AlbumArtUrl,
            track.AudioUrl,
            playbackUri,
            track.StartOffsetMs,
            track.DurationMs);
    }
}
