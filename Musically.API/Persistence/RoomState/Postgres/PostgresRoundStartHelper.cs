using Musically.API.Game;
using System.Security.Cryptography;
using Dapper;
using Musically.API.Contracts;
using Musically.API.Persistence.Shared;
using Musically.API.Security;
using Npgsql;

using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.RoomState.Postgres;

internal static class PostgresRoundStartHelper
{
    private sealed class RoomLockRow
    {
        public string RoomCode { get; init; } = string.Empty;
        public Guid HostUserId { get; init; }
        public string HostTokenHash { get; init; } = string.Empty;
        public string Status { get; init; } = string.Empty;
        public int TotalRounds { get; init; }
        public int SongsPerRound { get; init; } = 1;
        public string ProviderType { get; init; } = "local";
        public string? ExternalPlaylistId { get; init; }
        public Guid[]? PlaylistTrackIds { get; init; }
    }

    private sealed class RoundConfigLockRow
    {
        public string ProviderType { get; init; } = "local";
        public int EffectiveSongsCount { get; init; }
        public Guid[]? PlaylistTrackIds { get; init; }
        public Guid[]? QueuedTrackIds { get; init; }
    }

    private const string SelectTrackByIdSql = """
        SELECT
            t.track_id AS TrackId,
            t.raw_title AS RawTitle,
            t.clean_title AS CleanTitle,
            t.artist_name AS ArtistName,
            t.album_art_url AS AlbumArtUrl,
            t.provider_type AS ProviderType,
            COALESCE(NULLIF(t.audio_url, ''), NULLIF(t.external_track_id, ''), '') AS PlaybackUri,
            t.start_offset_ms AS StartOffsetMs,
            t.duration_ms AS DurationMs,
            t.release_year AS ReleaseYear
        FROM tracks t
        WHERE t.track_id = @TrackId
          AND t.is_active = true
        LIMIT 1;
        """;

    private const string SelectNextTrackSql = """
        SELECT
            t.track_id AS TrackId,
            t.raw_title AS RawTitle,
            t.clean_title AS CleanTitle,
            t.artist_name AS ArtistName,
            t.album_art_url AS AlbumArtUrl,
            t.provider_type AS ProviderType,
            COALESCE(NULLIF(t.audio_url, ''), NULLIF(t.external_track_id, ''), '') AS PlaybackUri,
            t.start_offset_ms AS StartOffsetMs,
            t.duration_ms AS DurationMs,
            t.release_year AS ReleaseYear
        FROM tracks t
        WHERE t.is_active = true
          AND t.provider_type = @ProviderType
        ORDER BY EXISTS (
            SELECT 1
            FROM rounds r
            WHERE r.room_code = @RoomCode
              AND r.track_id = t.track_id
        ) ASC, random()
        LIMIT 1;
        """;

    private const string SelectNextTrackFromPlaylistSql = """
        SELECT
            t.track_id AS TrackId,
            t.raw_title AS RawTitle,
            t.clean_title AS CleanTitle,
            t.artist_name AS ArtistName,
            t.album_art_url AS AlbumArtUrl,
            t.provider_type AS ProviderType,
            COALESCE(NULLIF(t.audio_url, ''), NULLIF(t.external_track_id, ''), '') AS PlaybackUri,
            t.start_offset_ms AS StartOffsetMs,
            t.duration_ms AS DurationMs,
            t.release_year AS ReleaseYear
        FROM tracks t
        WHERE t.is_active = true
          AND t.provider_type = @ProviderType
          AND t.track_id = ANY(@AllowedTrackIds)
        ORDER BY EXISTS (
            SELECT 1
            FROM rounds r
            WHERE r.room_code = @RoomCode
              AND r.track_id = t.track_id
        ) ASC, random()
        LIMIT 1;
        """;

    public static async Task<SelectedTrack> SelectTrackCoreAsync(
        NpgsqlDataSource dataSource,
        string roomCode,
        string? providerType,
        IReadOnlyCollection<Guid>? allowedTrackIds,
        Guid? preferredTrackId,
        CancellationToken cancellationToken)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);

        string effectiveProvider;
        if (!string.IsNullOrWhiteSpace(providerType))
        {
            effectiveProvider = providerType.Trim().ToLowerInvariant();
        }
        else
        {
            string? dbProvider = await connection.QuerySingleOrDefaultAsync<string?>(
                new CommandDefinition(
                    "SELECT provider_type FROM rooms WHERE room_code = @RoomCode;",
                    new { RoomCode = normalizedCode },
                    cancellationToken: cancellationToken));
            effectiveProvider = string.IsNullOrWhiteSpace(dbProvider) ? "local" : dbProvider.Trim().ToLowerInvariant();
        }

        Guid[]? allowedArray = allowedTrackIds is { Count: > 0 }
            ? allowedTrackIds.Distinct().ToArray()
            : null;

        SelectedTrack? track = await QueryNextTrackAsync(
            connection,
            normalizedCode,
            effectiveProvider,
            allowedArray,
            preferredTrackId,
            transaction: null,
            cancellationToken);

        return track ?? throw new InvalidOperationException("No active tracks are available.");
    }

    private static async Task<SelectedTrack?> QueryNextTrackAsync(
        NpgsqlConnection connection,
        string roomCode,
        string effectiveProvider,
        Guid[]? allowedArray,
        Guid? preferredTrackId,
        NpgsqlTransaction? transaction,
        CancellationToken cancellationToken)
    {
        if (preferredTrackId.HasValue)
        {
            SelectedTrack? preferred = await connection.QuerySingleOrDefaultAsync<SelectedTrack>(
                new CommandDefinition(
                    SelectTrackByIdSql,
                    new { TrackId = preferredTrackId.Value },
                    transaction: transaction,
                    cancellationToken: cancellationToken));
            if (preferred is not null)
            {
                return preferred;
            }
        }

        return allowedArray is { Length: > 0 }
            ? await connection.QuerySingleOrDefaultAsync<SelectedTrack>(
                new CommandDefinition(
                    SelectNextTrackFromPlaylistSql,
                    new { RoomCode = roomCode, ProviderType = effectiveProvider, AllowedTrackIds = allowedArray },
                    transaction: transaction,
                    cancellationToken: cancellationToken))
            : await connection.QuerySingleOrDefaultAsync<SelectedTrack>(
                new CommandDefinition(
                    SelectNextTrackSql,
                    new { RoomCode = roomCode, ProviderType = effectiveProvider },
                    transaction: transaction,
                    cancellationToken: cancellationToken));
    }

    public static async Task<StartedRoundRecord> StartRoundCoreAsync(
        NpgsqlDataSource dataSource,
        string roomCode,
        Guid hostUserId,
        string? hostToken,
        bool verifyHostToken,
        int roundNumber,
        int requestedGameRoundNumber,
        int requestedSongNumber,
        string maskedInitial,
        string? providerType,
        IReadOnlyCollection<Guid>? allowedTrackIds,
        Guid? preferredTrackId,
        CancellationToken cancellationToken)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

        const string lockRoomSql = """
            SELECT
                room_code AS RoomCode,
                host_user_id AS HostUserId,
                host_token_hash AS HostTokenHash,
                status AS Status,
                total_rounds AS TotalRounds,
                songs_per_round AS SongsPerRound,
                provider_type AS ProviderType,
                external_playlist_id AS ExternalPlaylistId,
                playlist_track_ids AS PlaylistTrackIds
            FROM rooms
            WHERE room_code = @RoomCode
            FOR UPDATE;
            """;

        RoomLockRow? room = await connection.QuerySingleOrDefaultAsync<RoomLockRow>(
            new CommandDefinition(lockRoomSql, new { RoomCode = normalizedCode }, transaction: transaction, cancellationToken: cancellationToken));

        if (room is null)
        {
            throw new InvalidOperationException($"Room '{normalizedCode}' was not found.");
        }

        if (room.HostUserId != hostUserId ||
            (verifyHostToken && !SecurityGuards.VerifyHostToken(hostToken, room.HostTokenHash)))
        {
            throw new InvalidOperationException("Invalid host credentials for this room.");
        }

        RoomStatus currentStatus = PostgresPersistenceHelpers.ParseRoomStatus(room.Status);
        if (currentStatus == RoomStatus.Finished)
        {
            throw new InvalidOperationException($"Room '{normalizedCode}' has already finished.");
        }

        int songsPerRound = Math.Max(1, room.SongsPerRound);
        int gameRoundNumber = requestedGameRoundNumber > 0
            ? requestedGameRoundNumber
            : (songsPerRound <= 1
                ? roundNumber
                : ((Math.Max(1, roundNumber) - 1) / songsPerRound) + 1);
        int songNumber = requestedSongNumber > 0
            ? requestedSongNumber
            : (songsPerRound <= 1
                ? 1
                : ((Math.Max(1, roundNumber) - 1) % songsPerRound) + 1);

        if (gameRoundNumber < 1 || gameRoundNumber > room.TotalRounds)
        {
            throw new InvalidOperationException($"Game round number {gameRoundNumber} is outside room total rounds (1..{room.TotalRounds}).");
        }

        const string loadRoundConfigSql = """
            SELECT
                provider_type AS ProviderType,
                effective_songs_count AS EffectiveSongsCount,
                playlist_track_ids AS PlaylistTrackIds,
                queued_track_ids AS QueuedTrackIds
            FROM game_round_configs
            WHERE room_code = @RoomCode
              AND game_round_number = @GameRoundNumber
            LIMIT 1;
            """;

        RoundConfigLockRow? roundConfig = await connection.QuerySingleOrDefaultAsync<RoundConfigLockRow>(
            new CommandDefinition(
                loadRoundConfigSql,
                new { RoomCode = normalizedCode, GameRoundNumber = gameRoundNumber },
                transaction: transaction,
                cancellationToken: cancellationToken));

        int effectiveSongsInRound = Math.Max(1, roundConfig?.EffectiveSongsCount ?? songsPerRound);
        if (songNumber < 1 || songNumber > effectiveSongsInRound)
        {
            throw new InvalidOperationException($"Song number {songNumber} is outside round {gameRoundNumber} songs (1..{effectiveSongsInRound}).");
        }

        string effectiveProvider = !string.IsNullOrWhiteSpace(providerType)
            ? providerType.Trim().ToLowerInvariant()
            : (!string.IsNullOrWhiteSpace(roundConfig?.ProviderType)
                ? roundConfig.ProviderType.Trim().ToLowerInvariant()
                : (!string.IsNullOrWhiteSpace(room.ProviderType) ? room.ProviderType.Trim().ToLowerInvariant() : "local"));

        Guid[]? allowedArray = allowedTrackIds is { Count: > 0 }
            ? allowedTrackIds.Distinct().ToArray()
            : (roundConfig?.PlaylistTrackIds is { Length: > 0 }
                ? roundConfig.PlaylistTrackIds
                : (room.PlaylistTrackIds is { Length: > 0 } ? room.PlaylistTrackIds : null));

        Guid? resolvedPreferredId = preferredTrackId;
        if (!resolvedPreferredId.HasValue &&
            roundConfig?.QueuedTrackIds is { Length: > 0 } queuedIds &&
            songNumber - 1 >= 0 &&
            songNumber - 1 < queuedIds.Length)
        {
            resolvedPreferredId = queuedIds[songNumber - 1];
        }

        SelectedTrack? track = await QueryNextTrackAsync(
            connection,
            normalizedCode,
            effectiveProvider,
            allowedArray,
            resolvedPreferredId,
            transaction,
            cancellationToken);

        if (track is null)
        {
            throw new InvalidOperationException("No active tracks are available.");
        }

        Guid roundId = Guid.NewGuid();
        int revealSeed = RandomNumberGenerator.GetInt32(1, int.MaxValue);

        const string insertRoundSql = """
            INSERT INTO rounds (
                round_id,
                room_code,
                round_number,
                game_round_number,
                song_number,
                track_id,
                reveal_seed
            ) VALUES (
                @RoundId,
                @RoomCode,
                @RoundNumber,
                @GameRoundNumber,
                @SongNumber,
                @TrackId,
                @RevealSeed
            );
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(
                insertRoundSql,
                new
                {
                    RoundId = roundId,
                    RoomCode = normalizedCode,
                    RoundNumber = roundNumber,
                    GameRoundNumber = gameRoundNumber,
                    SongNumber = songNumber,
                    track.TrackId,
                    RevealSeed = revealSeed
                },
                transaction: transaction,
                cancellationToken: cancellationToken));

        const string updateRoomSql = """
            UPDATE rooms
            SET current_round_number = @RoundNumber,
                current_game_round_number = @GameRoundNumber,
                current_song_number = @SongNumber,
                status = @Status,
                heartbeat_utc = now()
            WHERE room_code = @RoomCode;
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(
                updateRoomSql,
                new
                {
                    RoomCode = normalizedCode,
                    RoundNumber = roundNumber,
                    GameRoundNumber = gameRoundNumber,
                    SongNumber = songNumber,
                    Status = nameof(RoomStatus.Buffering)
                },
                transaction: transaction,
                cancellationToken: cancellationToken));

        string resetPlayerRoundSql = songNumber == 1
            ? """
            UPDATE room_players
            SET current_round_score = 0,
                current_song_score = 0,
                last_song_points = NULL
            WHERE room_code = @RoomCode;
            """
            : """
            UPDATE room_players
            SET current_song_score = 0,
                last_song_points = NULL
            WHERE room_code = @RoomCode;
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(
                resetPlayerRoundSql,
                new { RoomCode = normalizedCode },
                transaction: transaction,
                cancellationToken: cancellationToken));

        await transaction.CommitAsync(cancellationToken);

        return new StartedRoundRecord(
            roundId,
            normalizedCode,
            roundNumber,
            room.TotalRounds,
            revealSeed,
            maskedInitial ?? string.Empty,
            track,
            gameRoundNumber,
            songNumber,
            effectiveSongsInRound);
    }
}
