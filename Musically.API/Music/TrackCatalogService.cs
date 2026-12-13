using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Game;
using Musically.API.Persistence.Shared;
using Npgsql;

namespace Musically.API.Music;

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
    bool IsActive = true);

public sealed record UpdateTrackInput(
    string? RawTitle = null,
    string? CleanTitle = null,
    string? ArtistName = null,
    string? AlbumArtUrl = null,
    string? AudioUrl = null,
    int? StartOffsetMs = null,
    int? DurationMs = null,
    bool? IsActive = null);

public sealed record UpsertExternalTrackInput(
    string ProviderType,
    string ExternalTrackId,
    string RawTitle,
    string CleanTitle,
    string ArtistName,
    string? AlbumArtUrl,
    int StartOffsetMs,
    int DurationMs);

public sealed record TrackValidationError(string ErrorCode, string Message);

public sealed record TrackNotFound(Guid TrackId);

public sealed record TrackConflict(string Message);

public sealed record DeletedTrackResult(Guid TrackId);

public union CreateTrackOutcome(CatalogTrackRecord, TrackValidationError, TrackConflict);

public union UpdateTrackOutcome(CatalogTrackRecord, TrackValidationError, TrackNotFound);

public union DeleteTrackOutcome(DeletedTrackResult, TrackNotFound, TrackConflict);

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

/// <summary>
/// PostgreSQL implementation of <see cref="ITrackCatalogService"/> backed by the <c>tracks</c> table.
/// </summary>
public sealed class PostgresTrackCatalogService(NpgsqlDataSource dataSource) : ITrackCatalogService
{
    private sealed record TrackDbRow(
        Guid TrackId,
        string ProviderType,
        string? ExternalTrackId,
        string RawTitle,
        string CleanTitle,
        string ArtistName,
        string? AlbumArtUrl,
        string? AudioUrl,
        int StartOffsetMs,
        int DurationMs,
        bool IsActive,
        DateTime CreatedAtUtc)
    {
        public CatalogTrackRecord ToRecord() =>
            new(
                TrackId,
                ProviderType,
                ExternalTrackId,
                RawTitle,
                CleanTitle,
                ArtistName,
                AlbumArtUrl,
                AudioUrl,
                StartOffsetMs,
                DurationMs,
                IsActive,
                new DateTimeOffset(DateTime.SpecifyKind(CreatedAtUtc, DateTimeKind.Utc)));
    }

    private const string TrackColumns = """
        track_id AS TrackId,
        provider_type AS ProviderType,
        external_track_id AS ExternalTrackId,
        raw_title AS RawTitle,
        clean_title AS CleanTitle,
        artist_name AS ArtistName,
        album_art_url AS AlbumArtUrl,
        audio_url AS AudioUrl,
        start_offset_ms AS StartOffsetMs,
        duration_ms AS DurationMs,
        is_active AS IsActive,
        created_at_utc AS CreatedAtUtc
        """;

    public async Task<IReadOnlyList<CatalogTrackRecord>> ListTracksAsync(
        string? providerType = null,
        bool? isActive = null,
        CancellationToken cancellationToken = default)
    {
        string? normalizedProvider = string.IsNullOrWhiteSpace(providerType)
            ? null
            : TrackCatalogHelpers.NormalizeProvider(providerType);

        List<string> predicates = [];
        if (normalizedProvider is not null)
        {
            predicates.Add("provider_type = @ProviderType");
        }

        if (isActive.HasValue)
        {
            predicates.Add("is_active = @IsActive");
        }

        string whereClause = predicates.Count > 0
            ? $"WHERE {string.Join(" AND ", predicates)}"
            : string.Empty;

        string sql = $"""
            SELECT {TrackColumns}
            FROM tracks
            {whereClause}
            ORDER BY created_at_utc ASC, track_id ASC;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        IEnumerable<TrackDbRow> rows = await connection.QueryAsync<TrackDbRow>(
            new CommandDefinition(
                sql,
                new { ProviderType = normalizedProvider, IsActive = isActive },
                cancellationToken: cancellationToken));

        return rows.Select(r => r.ToRecord()).ToArray();
    }

    public async Task<CatalogTrackRecord?> GetTrackByIdAsync(
        Guid trackId,
        CancellationToken cancellationToken = default)
    {
        string sql = $"""
            SELECT {TrackColumns}
            FROM tracks
            WHERE track_id = @TrackId;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        TrackDbRow? row = await connection.QuerySingleOrDefaultAsync<TrackDbRow>(
            new CommandDefinition(sql, new { TrackId = trackId }, cancellationToken: cancellationToken));

        return row?.ToRecord();
    }

    public async Task<CreateTrackOutcome> CreateTrackAsync(
        CreateTrackInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        TrackValidationError? validationError = TrackCatalogHelpers.ValidateCreate(input);
        if (validationError is not null)
        {
            return validationError;
        }

        string providerType = TrackCatalogHelpers.NormalizeProvider(input.ProviderType);
        string rawTitle = input.RawTitle!.Trim();
        string cleanTitle = TrackCatalogHelpers.SanitizeCleanTitle(rawTitle, input.CleanTitle);
        string artistName = input.ArtistName!.Trim();

        string sql = $"""
            INSERT INTO tracks (
                provider_type,
                external_track_id,
                raw_title,
                clean_title,
                artist_name,
                album_art_url,
                audio_url,
                start_offset_ms,
                duration_ms,
                is_active
            ) VALUES (
                @ProviderType,
                @ExternalTrackId,
                @RawTitle,
                @CleanTitle,
                @ArtistName,
                @AlbumArtUrl,
                @AudioUrl,
                @StartOffsetMs,
                @DurationMs,
                @IsActive
            )
            RETURNING {TrackColumns};
            """;

        try
        {
            await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
            TrackDbRow row = await connection.QuerySingleAsync<TrackDbRow>(
                new CommandDefinition(
                    sql,
                    new
                    {
                        ProviderType = providerType,
                        ExternalTrackId = TrackCatalogHelpers.NormalizeOptional(input.ExternalTrackId),
                        RawTitle = rawTitle,
                        CleanTitle = cleanTitle,
                        ArtistName = artistName,
                        AlbumArtUrl = TrackCatalogHelpers.NormalizeOptional(input.AlbumArtUrl),
                        AudioUrl = TrackCatalogHelpers.NormalizeOptional(input.AudioUrl),
                        input.StartOffsetMs,
                        input.DurationMs,
                        input.IsActive
                    },
                    cancellationToken: cancellationToken));

            return row.ToRecord();
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return new TrackConflict("A track with the same providerType and externalTrackId already exists.");
        }
    }

    public async Task<UpdateTrackOutcome> UpdateTrackAsync(
        Guid trackId,
        UpdateTrackInput input,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);

        TrackValidationError? validationError = TrackCatalogHelpers.ValidateUpdate(input);
        if (validationError is not null)
        {
            return validationError;
        }

        CatalogTrackRecord? existing = await GetTrackByIdAsync(trackId, cancellationToken);
        if (existing is null)
        {
            return new TrackNotFound(trackId);
        }

        string nextRawTitle = input.RawTitle is not null ? input.RawTitle.Trim() : existing.RawTitle;
        string nextCleanTitle = input.CleanTitle is not null
            ? TrackCatalogHelpers.SanitizeCleanTitle(nextRawTitle, input.CleanTitle)
            : (input.RawTitle is not null
                ? TrackCatalogHelpers.SanitizeCleanTitle(nextRawTitle, null)
                : existing.CleanTitle);
        string nextArtistName = input.ArtistName is not null ? input.ArtistName.Trim() : existing.ArtistName;
        string? nextAlbumArtUrl = input.AlbumArtUrl is not null
            ? TrackCatalogHelpers.NormalizeOptional(input.AlbumArtUrl)
            : existing.AlbumArtUrl;
        string? nextAudioUrl = input.AudioUrl is not null
            ? TrackCatalogHelpers.NormalizeOptional(input.AudioUrl)
            : existing.AudioUrl;
        int nextStartOffsetMs = input.StartOffsetMs ?? existing.StartOffsetMs;
        int nextDurationMs = input.DurationMs ?? existing.DurationMs;
        bool nextIsActive = input.IsActive ?? existing.IsActive;

        string sql = $"""
            UPDATE tracks
            SET raw_title = @RawTitle,
                clean_title = @CleanTitle,
                artist_name = @ArtistName,
                album_art_url = @AlbumArtUrl,
                audio_url = @AudioUrl,
                start_offset_ms = @StartOffsetMs,
                duration_ms = @DurationMs,
                is_active = @IsActive
            WHERE track_id = @TrackId
            RETURNING {TrackColumns};
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        TrackDbRow? updated = await connection.QuerySingleOrDefaultAsync<TrackDbRow>(
            new CommandDefinition(
                sql,
                new
                {
                    TrackId = trackId,
                    RawTitle = nextRawTitle,
                    CleanTitle = nextCleanTitle,
                    ArtistName = nextArtistName,
                    AlbumArtUrl = nextAlbumArtUrl,
                    AudioUrl = nextAudioUrl,
                    StartOffsetMs = nextStartOffsetMs,
                    DurationMs = nextDurationMs,
                    IsActive = nextIsActive
                },
                cancellationToken: cancellationToken));

        return updated is null ? new TrackNotFound(trackId) : updated.ToRecord();
    }

    public async Task<DeleteTrackOutcome> DeleteTrackAsync(
        Guid trackId,
        CancellationToken cancellationToken = default)
    {
        const string sql = "DELETE FROM tracks WHERE track_id = @TrackId;";
        try
        {
            await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
            int affected = await connection.ExecuteAsync(
                new CommandDefinition(sql, new { TrackId = trackId }, cancellationToken: cancellationToken));

            return affected > 0 ? new DeletedTrackResult(trackId) : new TrackNotFound(trackId);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            return new TrackConflict("Track is referenced by existing game rounds; deactivate it with isActive=false instead.");
        }
    }

    public async Task<IReadOnlyList<ResolvedMusicTrack>> UpsertExternalTracksAsync(
        IReadOnlyList<UpsertExternalTrackInput> tracks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tracks);
        if (tracks.Count == 0)
        {
            return [];
        }

        string upsertSql = $"""
            INSERT INTO tracks (
                provider_type,
                external_track_id,
                raw_title,
                clean_title,
                artist_name,
                album_art_url,
                audio_url,
                start_offset_ms,
                duration_ms,
                is_active
            ) VALUES (
                @ProviderType,
                @ExternalTrackId,
                @RawTitle,
                @CleanTitle,
                @ArtistName,
                @AlbumArtUrl,
                NULL,
                @StartOffsetMs,
                @DurationMs,
                true
            )
            ON CONFLICT (provider_type, external_track_id) WHERE external_track_id IS NOT NULL DO UPDATE
            SET raw_title = EXCLUDED.raw_title,
                clean_title = EXCLUDED.clean_title,
                artist_name = EXCLUDED.artist_name,
                album_art_url = EXCLUDED.album_art_url,
                audio_url = NULL,
                start_offset_ms = EXCLUDED.start_offset_ms,
                duration_ms = EXCLUDED.duration_ms,
                is_active = true
            RETURNING {TrackColumns};
            """;

        List<ResolvedMusicTrack> results = new(tracks.Count);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

        foreach (UpsertExternalTrackInput item in tracks)
        {
            TrackDbRow row = await connection.QuerySingleAsync<TrackDbRow>(
                new CommandDefinition(
                    upsertSql,
                    new
                    {
                        ProviderType = TrackCatalogHelpers.NormalizeProvider(item.ProviderType),
                        ExternalTrackId = item.ExternalTrackId.Trim(),
                        RawTitle = item.RawTitle.Trim(),
                        CleanTitle = TrackCatalogHelpers.SanitizeCleanTitle(item.RawTitle, item.CleanTitle),
                        ArtistName = item.ArtistName.Trim(),
                        AlbumArtUrl = TrackCatalogHelpers.NormalizeOptional(item.AlbumArtUrl),
                        StartOffsetMs = Math.Max(0, item.StartOffsetMs),
                        DurationMs = Math.Max(1, item.DurationMs)
                    },
                    transaction: transaction,
                    cancellationToken: cancellationToken));

            results.Add(TrackCatalogHelpers.ToResolvedMusicTrack(row.ToRecord()));
        }

        await transaction.CommitAsync(cancellationToken);
        return results;
    }

    public async Task SeedLocalDemoTracksIfMissingAsync(
        IReadOnlyList<CatalogTrackRecord> demoTracks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(demoTracks);
        if (demoTracks.Count == 0)
        {
            return;
        }

        const string sql = """
            INSERT INTO tracks (
                track_id,
                provider_type,
                external_track_id,
                raw_title,
                clean_title,
                artist_name,
                album_art_url,
                audio_url,
                start_offset_ms,
                duration_ms,
                is_active
            ) VALUES (
                @TrackId,
                @ProviderType,
                @ExternalTrackId,
                @RawTitle,
                @CleanTitle,
                @ArtistName,
                @AlbumArtUrl,
                @AudioUrl,
                @StartOffsetMs,
                @DurationMs,
                @IsActive
            )
            ON CONFLICT (track_id) DO UPDATE
            SET start_offset_ms = EXCLUDED.start_offset_ms,
                duration_ms = EXCLUDED.duration_ms
            WHERE tracks.provider_type = 'local'
              AND (tracks.start_offset_ms <> EXCLUDED.start_offset_ms OR tracks.duration_ms <> EXCLUDED.duration_ms);
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

        foreach (CatalogTrackRecord track in demoTracks)
        {
            await connection.ExecuteAsync(
                new CommandDefinition(
                    sql,
                    new
                    {
                        track.TrackId,
                        track.ProviderType,
                        track.ExternalTrackId,
                        track.RawTitle,
                        track.CleanTitle,
                        track.ArtistName,
                        track.AlbumArtUrl,
                        track.AudioUrl,
                        track.StartOffsetMs,
                        track.DurationMs,
                        track.IsActive
                    },
                    transaction: transaction,
                    cancellationToken: cancellationToken));
        }

        await transaction.CommitAsync(cancellationToken);
    }
}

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
                Math.Max(1, item.DurationMs));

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
