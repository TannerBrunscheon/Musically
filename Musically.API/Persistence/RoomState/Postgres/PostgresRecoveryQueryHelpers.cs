using Dapper;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Shared;
using Npgsql;

using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.RoomState.Postgres;

internal static class PostgresRecoveryQueryHelpers
{
    private const string ExpireAbandonedRoomsSql = """
        WITH expired AS (
            UPDATE rooms
            SET status = 'Finished',
                heartbeat_utc = now()
            WHERE (@MaxActiveMs >= 0
                   AND status IN ('Buffering', 'Playing', 'Paused', 'RoundSummary', 'SongSummary', '1', '2', '3', '4', '6')
                   AND heartbeat_utc < now() - (@MaxActiveMs * interval '1 millisecond'))
               OR (@MaxLobbyMs >= 0
                   AND status IN ('Lobby', '0')
                   AND heartbeat_utc < now() - (@MaxLobbyMs * interval '1 millisecond'))
            RETURNING room_code
        )
        UPDATE rounds
        SET ended_at_utc = now()
        FROM expired
        WHERE rounds.room_code = expired.room_code
          AND rounds.started_at_utc IS NOT NULL
          AND rounds.ended_at_utc IS NULL;
        """;

    private const string ClaimRoomsSql = """
        WITH claimed AS (
            UPDATE rooms
            SET owner_instance_id = @OwnerInstanceId,
                heartbeat_utc = now()
            WHERE status IN ('Buffering', 'Playing', 'Paused', 'RoundSummary', 'SongSummary', '1', '2', '3', '4', '6')
              AND (heartbeat_utc < now() - (@StaleAfterMs * interval '1 millisecond')
                   OR (@IncludeOwnedOnStartup = true AND owner_instance_id = @OwnerInstanceId))
            RETURNING
                room_code AS RoomCode,
                host_user_id AS HostUserId,
                host_name AS HostName,
                host_token_hash AS HostTokenHash,
                display_token_hash AS DisplayTokenHash,
                status AS Status,
                current_round_number AS CurrentRoundNumber,
                total_rounds AS TotalRounds,
                songs_per_round AS SongsPerRound,
                scoring_mode AS ScoringMode,
                current_game_round_number AS CurrentGameRoundNumber,
                current_song_number AS CurrentSongNumber,
                owner_instance_id AS OwnerInstanceId,
                heartbeat_utc AS HeartbeatUtc,
                provider_type AS ProviderType,
                external_playlist_id AS ExternalPlaylistId,
                playlist_track_ids AS PlaylistTrackIds,
                end_song_early_enabled AS EndSongEarlyEnabled,
                auto_advance_enabled AS AutoAdvanceEnabled,
                summary_duration_ms AS SummaryDurationMs,
                scoreboard_reveal_interval_ms AS ScoreboardRevealIntervalMs
        )
        SELECT
            RoomCode,
            HostUserId,
            HostName,
            HostTokenHash,
            DisplayTokenHash,
            Status,
            CurrentRoundNumber,
            TotalRounds,
            SongsPerRound,
            ScoringMode,
            CurrentGameRoundNumber,
            CurrentSongNumber,
            OwnerInstanceId,
            HeartbeatUtc,
            ProviderType,
            ExternalPlaylistId,
            PlaylistTrackIds,
            EndSongEarlyEnabled,
            AutoAdvanceEnabled,
            SummaryDurationMs,
            ScoreboardRevealIntervalMs
        FROM claimed
        ORDER BY RoomCode ASC;
        """;

    private const string RoundsSql = """
        SELECT
            r.round_id AS RoundId,
            r.room_code AS RoomCode,
            r.round_number AS RoundNumber,
            r.game_round_number AS GameRoundNumber,
            r.song_number AS SongNumber,
            r.reveal_seed AS RevealSeed,
            r.started_at_utc AS StartedAtUtc,
            r.paused_at_utc AS PausedAtUtc,
            r.paused_duration_ms AS PausedDurationMs,
            r.drift_adjustment_ms AS DriftAdjustmentMs,
            r.last_known_audio_offset_ms AS LastKnownAudioOffsetMs,
            r.ended_at_utc AS EndedAtUtc,
            t.track_id AS TrackId,
            t.raw_title AS RawTitle,
            t.clean_title AS CleanTitle,
            t.artist_name AS ArtistName,
            t.album_art_url AS AlbumArtUrl,
            t.provider_type AS ProviderType,
            COALESCE(NULLIF(t.audio_url, ''), NULLIF(t.external_track_id, ''), '') AS PlaybackUri,
            t.start_offset_ms AS StartOffsetMs,
            t.duration_ms AS DurationMs
        FROM rounds r
        INNER JOIN tracks t ON t.track_id = r.track_id
        INNER JOIN rooms rm ON rm.room_code = r.room_code
        WHERE r.room_code = ANY(@RoomCodes)
          AND r.round_number = rm.current_round_number;
        """;

    private const string PlayersSql = """
        SELECT
            room_code AS RoomCode,
            player_session_id AS PlayerSessionId,
            public_player_id AS PublicPlayerId,
            user_id AS UserId,
            display_name AS DisplayName,
            total_score AS TotalScore,
            current_round_score AS CurrentRoundScore,
            current_song_score AS CurrentSongScore,
            COALESCE(last_song_points, 0) AS LastSongPoints,
            is_connected AS IsConnected,
            last_seen_utc AS LastSeenUtc
        FROM room_players
        WHERE room_code = ANY(@RoomCodes)
        ORDER BY total_score DESC, last_seen_utc ASC;
        """;

    private const string RoundConfigsSql = """
        SELECT
            room_code AS RoomCode,
            game_round_number AS GameRoundNumber,
            provider_type AS ProviderType,
            external_playlist_id AS ExternalPlaylistId,
            playlist_name AS PlaylistName,
            configured_songs_count AS ConfiguredSongsCount,
            effective_songs_count AS EffectiveSongsCount,
            is_capped_to_playlist AS IsCappedToPlaylist,
            playlist_track_ids AS PlaylistTrackIds,
            queued_track_ids AS QueuedTrackIds
        FROM game_round_configs
        WHERE room_code = ANY(@RoomCodes)
        ORDER BY room_code ASC, game_round_number ASC;
        """;

    private const string RoundPlayerScoresSql = """
        SELECT
            room_code AS RoomCode,
            game_round_number AS GameRoundNumber,
            player_session_id AS PlayerSessionId,
            round_score AS RoundScore,
            game_points_awarded AS GamePointsAwarded
        FROM game_round_player_scores
        WHERE room_code = ANY(@RoomCodes)
        ORDER BY game_round_number ASC;
        """;

    private const string KickedPlayersSql = """
        SELECT
            room_code AS RoomCode,
            player_session_id AS PlayerSessionId,
            public_player_id AS PublicPlayerId,
            user_id AS UserId
        FROM room_kicked_players
        WHERE room_code = ANY(@RoomCodes);
        """;

    private const string SolvesSql = """
        SELECT
            round_id AS RoundId,
            player_session_id AS PlayerSessionId,
            user_id AS UserId,
            points_awarded AS PointsAwarded,
            solve_time_ms AS SolveTimeMs,
            created_at_utc AS CreatedAtUtc,
            solve_target AS SolveTarget
        FROM round_results
        WHERE round_id = ANY(@RoundIds)
        ORDER BY created_at_utc ASC;
        """;

    public static async Task<IReadOnlyList<RecoveredRoomRecord>> ClaimAndQueryAsync(
        NpgsqlDataSource dataSource,
        string trimmedOwner,
        long staleAfterMs,
        bool includeOwnedOnStartup,
        long? maxActiveAbandonmentMs,
        long? maxLobbyAbandonmentMs,
        CancellationToken cancellationToken)
    {
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

        long maxActiveMs = maxActiveAbandonmentMs ?? -1L;
        long maxLobbyMs = maxLobbyAbandonmentMs ?? -1L;
        if (maxActiveMs >= 0 || maxLobbyMs >= 0)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                ExpireAbandonedRoomsSql,
                new { MaxActiveMs = maxActiveMs, MaxLobbyMs = maxLobbyMs },
                transaction: transaction,
                cancellationToken: cancellationToken));
        }

        List<ClaimedRoomRow> claimedRooms = (await connection.QueryAsync<ClaimedRoomRow>(
            new CommandDefinition(
                ClaimRoomsSql,
                new
                {
                    OwnerInstanceId = trimmedOwner,
                    StaleAfterMs = staleAfterMs,
                    IncludeOwnedOnStartup = includeOwnedOnStartup
                },
                transaction: transaction,
                cancellationToken: cancellationToken))).ToList();

        if (claimedRooms.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return [];
        }

        string[] roomCodes = claimedRooms.Select(r => r.RoomCode).ToArray();

        List<RecoveredRoundDbRow> roundRows = (await connection.QueryAsync<RecoveredRoundDbRow>(
            new CommandDefinition(RoundsSql, new { RoomCodes = roomCodes }, transaction: transaction, cancellationToken: cancellationToken)))
            .ToList();

        List<RecoveredPlayerDbRow> playerRows = (await connection.QueryAsync<RecoveredPlayerDbRow>(
            new CommandDefinition(PlayersSql, new { RoomCodes = roomCodes }, transaction: transaction, cancellationToken: cancellationToken)))
            .ToList();

        List<RecoveredRoundConfigDbRow> roundConfigRows = (await connection.QueryAsync<RecoveredRoundConfigDbRow>(
            new CommandDefinition(RoundConfigsSql, new { RoomCodes = roomCodes }, transaction: transaction, cancellationToken: cancellationToken)))
            .ToList();

        List<RecoveredRoundPlayerScoreDbRow> roundPlayerScoreRows = (await connection.QueryAsync<RecoveredRoundPlayerScoreDbRow>(
            new CommandDefinition(RoundPlayerScoresSql, new { RoomCodes = roomCodes }, transaction: transaction, cancellationToken: cancellationToken)))
            .ToList();

        List<RecoveredKickedPlayerDbRow> kickedPlayerRows = (await connection.QueryAsync<RecoveredKickedPlayerDbRow>(
            new CommandDefinition(KickedPlayersSql, new { RoomCodes = roomCodes }, transaction: transaction, cancellationToken: cancellationToken)))
            .ToList();

        Guid[] roundIds = roundRows.Select(r => r.RoundId).Distinct().ToArray();
        List<RecoveredSolveDbRow> solveRows = roundIds.Length == 0
            ? []
            : (await connection.QueryAsync<RecoveredSolveDbRow>(
                new CommandDefinition(SolvesSql, new { RoundIds = roundIds }, transaction: transaction, cancellationToken: cancellationToken)))
                .ToList();

        await transaction.CommitAsync(cancellationToken);

        return MapRecoveredRooms(
            claimedRooms,
            roundRows,
            playerRows,
            roundConfigRows,
            roundPlayerScoreRows,
            kickedPlayerRows,
            solveRows);
    }

    private static List<RecoveredRoomRecord> MapRecoveredRooms(
        List<ClaimedRoomRow> claimedRooms,
        List<RecoveredRoundDbRow> roundRows,
        List<RecoveredPlayerDbRow> playerRows,
        List<RecoveredRoundConfigDbRow> roundConfigRows,
        List<RecoveredRoundPlayerScoreDbRow> roundPlayerScoreRows,
        List<RecoveredKickedPlayerDbRow> kickedPlayerRows,
        List<RecoveredSolveDbRow> solveRows)
    {
        Dictionary<string, RecoveredRoundDbRow> roundsByRoom = roundRows.ToDictionary(r => r.RoomCode, StringComparer.Ordinal);
        ILookup<string, RecoveredPlayerDbRow> playersByRoom = playerRows.ToLookup(p => p.RoomCode, StringComparer.Ordinal);
        ILookup<string, RecoveredRoundConfigDbRow> configsByRoom = roundConfigRows.ToLookup(c => c.RoomCode, StringComparer.Ordinal);
        ILookup<string, RecoveredRoundPlayerScoreDbRow> roundScoresByRoom = roundPlayerScoreRows.ToLookup(s => s.RoomCode, StringComparer.Ordinal);
        ILookup<string, RecoveredKickedPlayerDbRow> kickedByRoom = kickedPlayerRows.ToLookup(k => k.RoomCode, StringComparer.Ordinal);
        ILookup<Guid, RecoveredSolveDbRow> solvesByRound = solveRows.ToLookup(s => s.RoundId);

        List<RecoveredRoomRecord> recovered = new(claimedRooms.Count);
        foreach (ClaimedRoomRow room in claimedRooms)
        {
            RecoveredRoundRecord? currentRound = null;
            IReadOnlyList<RecoveredRoundSolve> solves = [];

            if (roundsByRoom.TryGetValue(room.RoomCode, out RecoveredRoundDbRow? roundRow))
            {
                currentRound = new RecoveredRoundRecord(
                    roundRow.RoundId,
                    roundRow.RoundNumber,
                    roundRow.RevealSeed,
                    PostgresPersistenceHelpers.ToNullableUtcOffset(roundRow.StartedAtUtc),
                    PostgresPersistenceHelpers.ToNullableUtcOffset(roundRow.PausedAtUtc),
                    roundRow.PausedDurationMs,
                    roundRow.DriftAdjustmentMs,
                    roundRow.LastKnownAudioOffsetMs,
                    PostgresPersistenceHelpers.ToNullableUtcOffset(roundRow.EndedAtUtc),
                    new SelectedTrack(
                        roundRow.TrackId,
                        roundRow.RawTitle,
                        roundRow.CleanTitle,
                        roundRow.ArtistName,
                        roundRow.AlbumArtUrl,
                        roundRow.ProviderType,
                        roundRow.PlaybackUri,
                        roundRow.StartOffsetMs,
                        roundRow.DurationMs),
                    roundRow.GameRoundNumber,
                    roundRow.SongNumber);

                solves = solvesByRound[roundRow.RoundId]
                    .Select(s => new RecoveredRoundSolve(
                        s.RoundId,
                        s.PlayerSessionId,
                        s.UserId,
                        s.PointsAwarded,
                        s.SolveTimeMs,
                        PostgresPersistenceHelpers.ToUtcOffset(s.CreatedAtUtc),
                        s.SolveTarget))
                    .ToArray();
            }

            IReadOnlyList<RecoveredRoomPlayer> players = playersByRoom[room.RoomCode]
                .Select(p => new RecoveredRoomPlayer(
                    p.PlayerSessionId,
                    p.PublicPlayerId,
                    p.UserId,
                    p.DisplayName,
                    p.TotalScore,
                    p.IsConnected,
                    PostgresPersistenceHelpers.ToUtcOffset(p.LastSeenUtc),
                    p.CurrentRoundScore,
                    p.CurrentSongScore,
                    p.LastSongPoints))
                .ToArray();

            IReadOnlyList<RoomRoundPlanSpec>? roundPlans = configsByRoom[room.RoomCode]
                .Select(c => new RoomRoundPlanSpec(
                    c.GameRoundNumber,
                    string.IsNullOrWhiteSpace(c.ProviderType) ? "local" : c.ProviderType.Trim().ToLowerInvariant(),
                    c.ExternalPlaylistId,
                    c.PlaylistName,
                    c.ConfiguredSongsCount,
                    c.EffectiveSongsCount,
                    c.IsCappedToPlaylist,
                    c.PlaylistTrackIds is { Length: > 0 } ? c.PlaylistTrackIds : null,
                    c.QueuedTrackIds is { Length: > 0 } ? c.QueuedTrackIds : null))
                .ToArray();

            IReadOnlyList<RecoveredRoundPlayerScore>? roundPlayerScores = roundScoresByRoom[room.RoomCode]
                .Select(s => new RecoveredRoundPlayerScore(
                    s.GameRoundNumber,
                    s.PlayerSessionId,
                    s.RoundScore,
                    s.GamePointsAwarded))
                .ToArray();

            IReadOnlyList<RecoveredKickedPlayer>? kickedPlayers = kickedByRoom[room.RoomCode]
                .Select(k => new RecoveredKickedPlayer(k.PlayerSessionId, k.PublicPlayerId, k.UserId))
                .ToArray();

            recovered.Add(new RecoveredRoomRecord(
                room.RoomCode,
                room.HostUserId,
                room.HostName,
                room.HostTokenHash,
                PostgresPersistenceHelpers.ParseRoomStatus(room.Status),
                room.CurrentRoundNumber,
                room.TotalRounds,
                room.OwnerInstanceId,
                PostgresPersistenceHelpers.ToUtcOffset(room.HeartbeatUtc),
                currentRound,
                players,
                solves,
                string.IsNullOrWhiteSpace(room.ProviderType) ? "local" : room.ProviderType,
                room.ExternalPlaylistId,
                room.PlaylistTrackIds is { Length: > 0 } ? room.PlaylistTrackIds : null,
                Math.Max(1, room.SongsPerRound),
                PostgresPersistenceHelpers.ParseScoringMode(room.ScoringMode),
                room.CurrentGameRoundNumber,
                room.CurrentSongNumber,
                roundPlans is { Count: > 0 } ? roundPlans : null,
                roundPlayerScores is { Count: > 0 } ? roundPlayerScores : null,
                room.DisplayTokenHash,
                kickedPlayers is { Count: > 0 } ? kickedPlayers : null,
                room.EndSongEarlyEnabled,
                room.AutoAdvanceEnabled,
                RoomRuntimeState.ClampSummaryDurationMs(room.SummaryDurationMs),
                ScoreCalculator.AllowedRevealStepIntervalsMs.Contains(room.ScoreboardRevealIntervalMs)
                    ? room.ScoreboardRevealIntervalMs
                    : ScoreCalculator.DefaultRevealStepIntervalMs));
        }

        return recovered;
    }

    private sealed class ClaimedRoomRow
    {
        public string RoomCode { get; init; } = string.Empty;
        public Guid HostUserId { get; init; }
        public string HostName { get; init; } = string.Empty;
        public string HostTokenHash { get; init; } = string.Empty;
        public string? DisplayTokenHash { get; init; }
        public string Status { get; init; } = string.Empty;
        public int CurrentRoundNumber { get; init; }
        public int TotalRounds { get; init; }
        public int SongsPerRound { get; init; } = 1;
        public string ScoringMode { get; init; } = nameof(Contracts.ScoringMode.Absolute);
        public int CurrentGameRoundNumber { get; init; }
        public int CurrentSongNumber { get; init; }
        public string OwnerInstanceId { get; init; } = string.Empty;
        public DateTime HeartbeatUtc { get; init; }
        public string ProviderType { get; init; } = "local";
        public string? ExternalPlaylistId { get; init; }
        public Guid[]? PlaylistTrackIds { get; init; }
        public bool EndSongEarlyEnabled { get; init; } = true;
        public bool AutoAdvanceEnabled { get; init; }
        public int SummaryDurationMs { get; init; } = RoomRuntimeState.DefaultSummaryDurationMs;
        public int ScoreboardRevealIntervalMs { get; init; } = ScoreCalculator.DefaultRevealStepIntervalMs;
    }

    private sealed record RecoveredRoundDbRow(
        Guid RoundId,
        string RoomCode,
        int RoundNumber,
        int GameRoundNumber,
        int SongNumber,
        int RevealSeed,
        DateTime? StartedAtUtc,
        DateTime? PausedAtUtc,
        int PausedDurationMs,
        int DriftAdjustmentMs,
        int LastKnownAudioOffsetMs,
        DateTime? EndedAtUtc,
        Guid TrackId,
        string RawTitle,
        string CleanTitle,
        string ArtistName,
        string? AlbumArtUrl,
        string ProviderType,
        string PlaybackUri,
        int StartOffsetMs,
        int DurationMs);

    private sealed record RecoveredPlayerDbRow(
        string RoomCode,
        string PlayerSessionId,
        Guid PublicPlayerId,
        Guid? UserId,
        string DisplayName,
        int TotalScore,
        int CurrentRoundScore,
        int CurrentSongScore,
        int LastSongPoints,
        bool IsConnected,
        DateTime LastSeenUtc);

    private sealed class RecoveredRoundConfigDbRow
    {
        public string RoomCode { get; init; } = string.Empty;
        public int GameRoundNumber { get; init; }
        public string ProviderType { get; init; } = "local";
        public string? ExternalPlaylistId { get; init; }
        public string? PlaylistName { get; init; }
        public int ConfiguredSongsCount { get; init; }
        public int EffectiveSongsCount { get; init; }
        public bool IsCappedToPlaylist { get; init; }
        public Guid[]? PlaylistTrackIds { get; init; }
        public Guid[]? QueuedTrackIds { get; init; }
    }

    private sealed record RecoveredRoundPlayerScoreDbRow(string RoomCode, int GameRoundNumber, string PlayerSessionId, int RoundScore, int GamePointsAwarded);

    private sealed record RecoveredKickedPlayerDbRow(string RoomCode, string PlayerSessionId, Guid PublicPlayerId, Guid? UserId);

    private sealed record RecoveredSolveDbRow(Guid RoundId, string PlayerSessionId, Guid? UserId, int PointsAwarded, int SolveTimeMs, DateTime CreatedAtUtc, string SolveTarget);
}
