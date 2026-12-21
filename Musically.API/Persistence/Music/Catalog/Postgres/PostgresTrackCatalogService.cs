using Dapper;
using Musically.API.Music;
using Npgsql;

using Musically.API.Persistence.Music.Catalog;

namespace Musically.API.Persistence.Music.Catalog.Postgres;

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
        DateTime CreatedAtUtc,
        int? ReleaseYear = null)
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
                new DateTimeOffset(DateTime.SpecifyKind(CreatedAtUtc, DateTimeKind.Utc)),
                ReleaseYear);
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
        created_at_utc AS CreatedAtUtc,
        release_year AS ReleaseYear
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
                release_year,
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
                @ReleaseYear,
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
                release_year = COALESCE(EXCLUDED.release_year, tracks.release_year),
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
                        item.ReleaseYear,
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
