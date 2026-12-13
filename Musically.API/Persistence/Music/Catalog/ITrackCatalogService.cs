using Musically.API.Music;

namespace Musically.API.Persistence.Music.Catalog;

public interface ITrackCatalogService
{
    Task<IReadOnlyList<CatalogTrackRecord>> ListTracksAsync(
        string? providerType = null,
        bool? isActive = null,
        CancellationToken cancellationToken = default);

    Task<CatalogTrackRecord?> GetTrackByIdAsync(
        Guid trackId,
        CancellationToken cancellationToken = default);

    Task<CreateTrackOutcome> CreateTrackAsync(
        CreateTrackInput input,
        CancellationToken cancellationToken = default);

    Task<UpdateTrackOutcome> UpdateTrackAsync(
        Guid trackId,
        UpdateTrackInput input,
        CancellationToken cancellationToken = default);

    Task<DeleteTrackOutcome> DeleteTrackAsync(
        Guid trackId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ResolvedMusicTrack>> UpsertExternalTracksAsync(
        IReadOnlyList<UpsertExternalTrackInput> tracks,
        CancellationToken cancellationToken = default);

    Task SeedLocalDemoTracksIfMissingAsync(
        IReadOnlyList<CatalogTrackRecord> demoTracks,
        CancellationToken cancellationToken = default);
}
