using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Persistence.Music.Catalog;

namespace Musically.API.Music.Local;

/// <summary>
/// Idempotently seeds the 5 bundled royalty-free demo tracks on startup into PostgreSQL
/// (<c>ON CONFLICT DO NOTHING</c>) or the in-memory store so environments without <c>seeds/</c> work out of the box.
/// </summary>
public sealed class LocalDemoTrackSeeder(
    ITrackCatalogService trackCatalog,
    ILogger<LocalDemoTrackSeeder>? logger = null) : IHostedService
{
    private readonly ILogger<LocalDemoTrackSeeder> _logger = logger ?? NullLogger<LocalDemoTrackSeeder>.Instance;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await trackCatalog.SeedLocalDemoTracksIfMissingAsync(LocalDemoTrackCatalog.Tracks, cancellationToken);
        _logger.LogInformation("Verified {TrackCount} built-in local demo tracks are seeded.", LocalDemoTrackCatalog.Tracks.Count);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
