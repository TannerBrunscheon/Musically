using Musically.API.Music;
using Musically.API.Persistence.Shared;

using Musically.API.Persistence.Music.Catalog;

namespace Musically.API.Persistence.Music.Catalog.InMemory;

/// <summary>
/// In-memory <see cref="ITrackCatalogService"/> synchronized with <see cref="InMemoryRoomDatabase"/>
/// when PostgreSQL is not configured.
/// </summary>
public sealed class InMemoryTrackCatalogService(InMemoryRoomDatabase? database = null) : ITrackCatalogService
{
    private readonly InMemoryRoomDatabase _store = database ?? new InMemoryRoomDatabase();

    public Task<IReadOnlyList<CatalogTrackRecord>> ListTracksAsync(
        string? providerType = null,
        bool? isActive = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_store.GetCatalogSnapshot(providerType, isActive));
    }

    public Task<CatalogTrackRecord?> GetTrackByIdAsync(
        Guid trackId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_store.GetCatalogTrack(trackId));
    }

    public Task<CreateTrackOutcome> CreateTrackAsync(
        CreateTrackInput input,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(input);

        TrackValidationError? validationError = TrackCatalogHelpers.ValidateCreate(input);
        if (validationError is not null)
        {
            return Task.FromResult<CreateTrackOutcome>(validationError);
        }

        string rawTitle = input.RawTitle!.Trim();
        CatalogTrackRecord record = new(
            Guid.NewGuid(),
            TrackCatalogHelpers.NormalizeProvider(input.ProviderType),
            TrackCatalogHelpers.NormalizeOptional(input.ExternalTrackId),
            rawTitle,
            TrackCatalogHelpers.SanitizeCleanTitle(rawTitle, input.CleanTitle),
            input.ArtistName!.Trim(),
            TrackCatalogHelpers.NormalizeOptional(input.AlbumArtUrl),
            TrackCatalogHelpers.NormalizeOptional(input.AudioUrl),
            input.StartOffsetMs,
            input.DurationMs,
            input.IsActive,
            DateTimeOffset.UtcNow);

        bool added = _store.TryAddCatalogTrack(record);
        return Task.FromResult<CreateTrackOutcome>(
            added ? record : new TrackConflict("A track with the same providerType and externalTrackId already exists."));
    }

    public Task<UpdateTrackOutcome> UpdateTrackAsync(
        Guid trackId,
        UpdateTrackInput input,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(input);

        TrackValidationError? validationError = TrackCatalogHelpers.ValidateUpdate(input);
        if (validationError is not null)
        {
            return Task.FromResult<UpdateTrackOutcome>(validationError);
        }

        CatalogTrackRecord? updated = _store.UpdateCatalogTrack(trackId, existing =>
        {
            string nextRawTitle = input.RawTitle is not null ? input.RawTitle.Trim() : existing.RawTitle;
            string nextCleanTitle = input.CleanTitle is not null
                ? TrackCatalogHelpers.SanitizeCleanTitle(nextRawTitle, input.CleanTitle)
                : (input.RawTitle is not null
                    ? TrackCatalogHelpers.SanitizeCleanTitle(nextRawTitle, null)
                    : existing.CleanTitle);

            return existing with
            {
                RawTitle = nextRawTitle,
                CleanTitle = nextCleanTitle,
                ArtistName = input.ArtistName is not null ? input.ArtistName.Trim() : existing.ArtistName,
                AlbumArtUrl = input.AlbumArtUrl is not null
                    ? TrackCatalogHelpers.NormalizeOptional(input.AlbumArtUrl)
                    : existing.AlbumArtUrl,
                AudioUrl = input.AudioUrl is not null
                    ? TrackCatalogHelpers.NormalizeOptional(input.AudioUrl)
                    : existing.AudioUrl,
                StartOffsetMs = input.StartOffsetMs ?? existing.StartOffsetMs,
                DurationMs = input.DurationMs ?? existing.DurationMs,
                IsActive = input.IsActive ?? existing.IsActive
            };
        });

        return Task.FromResult<UpdateTrackOutcome>(updated is null ? new TrackNotFound(trackId) : updated);
    }

    public Task<DeleteTrackOutcome> DeleteTrackAsync(
        Guid trackId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (_store.IsTrackReferencedByAnyRoom(trackId))
        {
            return Task.FromResult<DeleteTrackOutcome>(
                new TrackConflict("Track is referenced by existing game rounds; deactivate it with isActive=false instead."));
        }

        bool removed = _store.RemoveCatalogTrack(trackId);
        return Task.FromResult<DeleteTrackOutcome>(removed ? new DeletedTrackResult(trackId) : new TrackNotFound(trackId));
    }

    public Task<IReadOnlyList<ResolvedMusicTrack>> UpsertExternalTracksAsync(
        IReadOnlyList<UpsertExternalTrackInput> tracks,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(tracks);

        List<ResolvedMusicTrack> results = new(tracks.Count);
        foreach (UpsertExternalTrackInput item in tracks)
        {
            CatalogTrackRecord upserted = _store.UpsertExternalCatalogTrack(
                TrackCatalogHelpers.NormalizeProvider(item.ProviderType),
                item.ExternalTrackId.Trim(),
                item.RawTitle.Trim(),
                TrackCatalogHelpers.SanitizeCleanTitle(item.RawTitle, item.CleanTitle),
                item.ArtistName.Trim(),
                TrackCatalogHelpers.NormalizeOptional(item.AlbumArtUrl),
                Math.Max(0, item.StartOffsetMs),
                Math.Max(1, item.DurationMs),
                item.ReleaseYear);

            results.Add(TrackCatalogHelpers.ToResolvedMusicTrack(upserted));
        }

        return Task.FromResult<IReadOnlyList<ResolvedMusicTrack>>(results);
    }

    public Task SeedLocalDemoTracksIfMissingAsync(
        IReadOnlyList<CatalogTrackRecord> demoTracks,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(demoTracks);
        _store.SeedMissingLocalDemoTracks(demoTracks);
        return Task.CompletedTask;
    }
}
