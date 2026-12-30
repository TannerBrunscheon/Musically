using Musically.API.Game;
using Dapper;
using Musically.API.Contracts;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Shared;
using Npgsql;

using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.RoomState.Postgres;

public sealed class PostgresRoundStore(NpgsqlDataSource dataSource) : IRoundStore
{
    private const string SelectTracksByIdsSql = """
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
        WHERE t.track_id = ANY(@TrackIds);
        """;

    public Task<SelectedTrack> SelectNextTrackAsync(
        string roomCode,
        CancellationToken cancellationToken = default) =>
        SelectNextTrackAsync(roomCode, providerType: null, allowedTrackIds: null, preferredTrackId: null, cancellationToken);

    public Task<SelectedTrack> SelectNextTrackAsync(
        string roomCode,
        string? providerType,
        IReadOnlyCollection<Guid>? allowedTrackIds,
        Guid? preferredTrackId,
        CancellationToken cancellationToken = default) =>
        PostgresRoundStartHelper.SelectTrackCoreAsync(
            dataSource,
            roomCode,
            providerType,
            allowedTrackIds,
            preferredTrackId,
            cancellationToken);

    public Task<StartedRoundRecord> StartRoundAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int roundNumber,
        int gameRoundNumber,
        int songNumber,
        string maskedInitial,
        string? providerType = null,
        IReadOnlyCollection<Guid>? allowedTrackIds = null,
        Guid? preferredTrackId = null,
        CancellationToken cancellationToken = default) =>
        PostgresRoundStartHelper.StartRoundCoreAsync(
            dataSource,
            roomCode,
            hostUserId,
            hostToken,
            verifyHostToken: true,
            roundNumber,
            gameRoundNumber,
            songNumber,
            maskedInitial,
            providerType,
            allowedTrackIds,
            preferredTrackId,
            cancellationToken);

    public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
        string roomCode,
        Guid hostUserId,
        int roundNumber,
        int gameRoundNumber,
        int songNumber,
        string maskedInitial,
        string? providerType = null,
        IReadOnlyCollection<Guid>? allowedTrackIds = null,
        Guid? preferredTrackId = null,
        CancellationToken cancellationToken = default) =>
        PostgresRoundStartHelper.StartRoundCoreAsync(
            dataSource,
            roomCode,
            hostUserId,
            hostToken: null,
            verifyHostToken: false,
            roundNumber,
            gameRoundNumber,
            songNumber,
            maskedInitial,
            providerType,
            allowedTrackIds,
            preferredTrackId,
            cancellationToken);

    public async Task UpdateRoundPlanConfigAsync(
        string roomCode,
        RoomRoundPlanSpec updatedPlan,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(updatedPlan);
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);

        const string sql = """
            INSERT INTO game_round_configs (
                room_code, game_round_number, provider_type, external_playlist_id,
                playlist_name, configured_songs_count, effective_songs_count,
                is_capped_to_playlist, playlist_track_ids, queued_track_ids,
                is_theme_round, secret_theme_answer, theme_reveal_timing, theme_reward_type, song_duration_seconds_override
            ) VALUES (
                @RoomCode, @GameRoundNumber, @ProviderType, @ExternalPlaylistId,
                @PlaylistName, @ConfiguredSongsCount, @EffectiveSongsCount,
                @IsCappedToPlaylist, @PlaylistTrackIds, @QueuedTrackIds,
                @IsThemeRound, @SecretThemeAnswer, @ThemeRevealTiming, @ThemeRewardType, @SongDurationSecondsOverride
            )
            ON CONFLICT (room_code, game_round_number) DO UPDATE
            SET provider_type = EXCLUDED.provider_type,
                external_playlist_id = EXCLUDED.external_playlist_id,
                playlist_name = EXCLUDED.playlist_name,
                configured_songs_count = EXCLUDED.configured_songs_count,
                effective_songs_count = EXCLUDED.effective_songs_count,
                is_capped_to_playlist = EXCLUDED.is_capped_to_playlist,
                playlist_track_ids = EXCLUDED.playlist_track_ids,
                queued_track_ids = EXCLUDED.queued_track_ids,
                is_theme_round = EXCLUDED.is_theme_round,
                secret_theme_answer = EXCLUDED.secret_theme_answer,
                theme_reveal_timing = EXCLUDED.theme_reveal_timing,
                theme_reward_type = EXCLUDED.theme_reward_type,
                song_duration_seconds_override = EXCLUDED.song_duration_seconds_override;
            """;

        await PostgresPersistenceHelpers.ExecuteInTransactionAsync(
            dataSource,
            sql,
            new
            {
                RoomCode = normalizedCode,
                updatedPlan.GameRoundNumber,
                ProviderType = string.IsNullOrWhiteSpace(updatedPlan.ProviderType)
                    ? "local"
                    : updatedPlan.ProviderType.Trim().ToLowerInvariant(),
                ExternalPlaylistId = string.IsNullOrWhiteSpace(updatedPlan.ExternalPlaylistId)
                    ? null
                    : updatedPlan.ExternalPlaylistId.Trim(),
                PlaylistName = string.IsNullOrWhiteSpace(updatedPlan.PlaylistName)
                    ? null
                    : updatedPlan.PlaylistName.Trim(),
                updatedPlan.ConfiguredSongsCount,
                updatedPlan.EffectiveSongsCount,
                updatedPlan.IsCappedToPlaylist,
                PlaylistTrackIds = updatedPlan.PlaylistTrackIds is { Count: > 0 }
                    ? updatedPlan.PlaylistTrackIds.Distinct().ToArray()
                    : null,
                QueuedTrackIds = updatedPlan.QueuedTrackIds is { Count: > 0 }
                    ? updatedPlan.QueuedTrackIds.ToArray()
                    : null,
                updatedPlan.IsThemeRound,
                SecretThemeAnswer = string.IsNullOrWhiteSpace(updatedPlan.SecretThemeAnswer)
                    ? null
                    : updatedPlan.SecretThemeAnswer.Trim(),
                ThemeRevealTiming = updatedPlan.ThemeRevealTimingOverride.HasValue
                    ? (int)updatedPlan.ThemeRevealTimingOverride.Value
                    : (int?)null,
                ThemeRewardType = updatedPlan.ThemeRewardTypeOverride.HasValue
                    ? (int)updatedPlan.ThemeRewardTypeOverride.Value
                    : (int?)null,
                updatedPlan.SongDurationSecondsOverride
            },
            cancellationToken);
    }

    public async Task SyncRoundPlansAndTotalRoundsAsync(
        string roomCode,
        int totalRounds,
        IReadOnlyList<RoomRoundPlanSpec> plans,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plans);
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

        await connection.ExecuteAsync(
            new CommandDefinition(
                "UPDATE rooms SET total_rounds = @TotalRounds WHERE room_code = @RoomCode;",
                new { RoomCode = normalizedCode, TotalRounds = totalRounds },
                transaction: transaction,
                cancellationToken: cancellationToken));

        await connection.ExecuteAsync(
            new CommandDefinition(
                "DELETE FROM game_round_configs WHERE room_code = @RoomCode;",
                new { RoomCode = normalizedCode },
                transaction: transaction,
                cancellationToken: cancellationToken));

        const string insertSql = """
            INSERT INTO game_round_configs (
                room_code, game_round_number, provider_type, external_playlist_id,
                playlist_name, configured_songs_count, effective_songs_count,
                is_capped_to_playlist, playlist_track_ids, queued_track_ids,
                is_theme_round, secret_theme_answer, theme_reveal_timing, theme_reward_type, song_duration_seconds_override
            ) VALUES (
                @RoomCode, @GameRoundNumber, @ProviderType, @ExternalPlaylistId,
                @PlaylistName, @ConfiguredSongsCount, @EffectiveSongsCount,
                @IsCappedToPlaylist, @PlaylistTrackIds, @QueuedTrackIds,
                @IsThemeRound, @SecretThemeAnswer, @ThemeRevealTiming, @ThemeRewardType, @SongDurationSecondsOverride
            );
            """;

        foreach (RoomRoundPlanSpec plan in plans)
        {
            await connection.ExecuteAsync(
                new CommandDefinition(
                    insertSql,
                    new
                    {
                        RoomCode = normalizedCode,
                        plan.GameRoundNumber,
                        ProviderType = string.IsNullOrWhiteSpace(plan.ProviderType)
                            ? "local"
                            : plan.ProviderType.Trim().ToLowerInvariant(),
                        ExternalPlaylistId = string.IsNullOrWhiteSpace(plan.ExternalPlaylistId)
                            ? null
                            : plan.ExternalPlaylistId.Trim(),
                        PlaylistName = string.IsNullOrWhiteSpace(plan.PlaylistName)
                            ? null
                            : plan.PlaylistName.Trim(),
                        plan.ConfiguredSongsCount,
                        plan.EffectiveSongsCount,
                        plan.IsCappedToPlaylist,
                        PlaylistTrackIds = plan.PlaylistTrackIds is { Count: > 0 }
                            ? plan.PlaylistTrackIds.Distinct().ToArray()
                            : null,
                        QueuedTrackIds = plan.QueuedTrackIds is { Count: > 0 }
                            ? plan.QueuedTrackIds.ToArray()
                            : null,
                        plan.IsThemeRound,
                        SecretThemeAnswer = string.IsNullOrWhiteSpace(plan.SecretThemeAnswer)
                            ? null
                            : plan.SecretThemeAnswer.Trim(),
                        ThemeRevealTiming = plan.ThemeRevealTimingOverride.HasValue
                            ? (int)plan.ThemeRevealTimingOverride.Value
                            : (int?)null,
                        ThemeRewardType = plan.ThemeRewardTypeOverride.HasValue
                            ? (int)plan.ThemeRewardTypeOverride.Value
                            : (int?)null,
                        plan.SongDurationSecondsOverride
                    },
                    transaction: transaction,
                    cancellationToken: cancellationToken));
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SelectedTrack>> GetTracksByIdsAsync(
        IReadOnlyCollection<Guid> trackIds,
        CancellationToken cancellationToken = default)
    {
        if (trackIds is null || trackIds.Count == 0)
        {
            return [];
        }

        Guid[] distinctIds = trackIds.Distinct().ToArray();
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        IEnumerable<SelectedTrack> rows = await connection.QueryAsync<SelectedTrack>(
            new CommandDefinition(SelectTracksByIdsSql, new { TrackIds = distinctIds }, cancellationToken: cancellationToken));
        return rows.ToArray();
    }

    public async Task CompleteRoundAsync(
        string roomCode,
        Guid roundId,
        DateTimeOffset endedAtUtc,
        CompleteRoundPersistenceOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        CompleteRoundPersistenceOptions effectiveOptions = options
            ?? new CompleteRoundPersistenceOptions(RoomStatus.RoundSummary, 0, 0, PersistRoundSummaryScores: false);

        const string updateRoundAndRoomSql = """
            UPDATE rounds
            SET ended_at_utc = @EndedAtUtc
            WHERE round_id = @RoundId
              AND room_code = @RoomCode;

            UPDATE rooms
            SET status = @Status,
                heartbeat_utc = now()
            WHERE room_code = @RoomCode;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

        await connection.ExecuteAsync(
            new CommandDefinition(
                updateRoundAndRoomSql,
                new
                {
                    RoomCode = normalizedCode,
                    RoundId = roundId,
                    EndedAtUtc = endedAtUtc.UtcDateTime,
                    Status = effectiveOptions.NextRoomStatus.ToString()
                },
                transaction: transaction,
                cancellationToken: cancellationToken));

        if (effectiveOptions.PlayerScores is { Count: > 0 } scores)
        {
            const string updatePlayerSql = """
                UPDATE room_players
                SET current_song_score = @CurrentSongScore,
                    current_round_score = @CurrentRoundScore,
                    last_song_points = @LastSongPoints,
                    total_score = @TotalScore
                WHERE room_code = @RoomCode
                  AND player_session_id = @PlayerSessionId;
                """;

            foreach (PlayerScoreSnapshotRecord score in scores)
            {
                await connection.ExecuteAsync(
                    new CommandDefinition(
                        updatePlayerSql,
                        new
                        {
                            RoomCode = normalizedCode,
                            score.PlayerSessionId,
                            score.CurrentSongScore,
                            score.CurrentRoundScore,
                            score.LastSongPoints,
                            score.TotalScore
                        },
                        transaction: transaction,
                        cancellationToken: cancellationToken));
            }

            if (effectiveOptions.PersistRoundSummaryScores && effectiveOptions.GameRoundNumber > 0)
            {
                const string upsertRoundPlayerScoreSql = """
                    INSERT INTO game_round_player_scores (
                        room_code, game_round_number, player_session_id, round_score, game_points_awarded
                    ) VALUES (
                        @RoomCode, @GameRoundNumber, @PlayerSessionId, @RoundScore, @GamePointsAwarded
                    )
                    ON CONFLICT (room_code, game_round_number, player_session_id) DO UPDATE
                    SET round_score = EXCLUDED.round_score,
                        game_points_awarded = EXCLUDED.game_points_awarded;
                    """;

                foreach (PlayerScoreSnapshotRecord score in scores)
                {
                    await connection.ExecuteAsync(
                        new CommandDefinition(
                            upsertRoundPlayerScoreSql,
                            new
                            {
                                RoomCode = normalizedCode,
                                effectiveOptions.GameRoundNumber,
                                score.PlayerSessionId,
                                RoundScore = score.CurrentRoundScore,
                                score.GamePointsAwarded
                            },
                            transaction: transaction,
                            cancellationToken: cancellationToken));
                }
            }
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
