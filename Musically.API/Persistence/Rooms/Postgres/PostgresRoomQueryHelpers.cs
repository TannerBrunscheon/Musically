using Dapper;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Persistence.Shared;
using Npgsql;

using Musically.API.Persistence.Rooms;

namespace Musically.API.Persistence.Rooms.Postgres;

internal static class PostgresRoomQueryHelpers
{
    internal sealed class RoomDbRow
    {
        public string RoomCode { get; init; } = string.Empty;
        public Guid HostUserId { get; init; }
        public string HostTokenHash { get; init; } = string.Empty;
        public string? DisplayTokenHash { get; init; }
        public string Status { get; init; } = string.Empty;
        public int CurrentRoundNumber { get; init; }
        public int TotalRounds { get; init; }
        public int SongsPerRound { get; init; } = 1;
        public string ScoringMode { get; init; } = nameof(Contracts.ScoringMode.Absolute);
        public int CurrentGameRoundNumber { get; init; }
        public int CurrentSongNumber { get; init; }
        public string ProviderType { get; init; } = "local";
        public string? ExternalPlaylistId { get; init; }
        public Guid[]? PlaylistTrackIds { get; init; }
        public bool EndSongEarlyEnabled { get; init; } = true;
        public bool AutoAdvanceEnabled { get; init; }
        public int SummaryDurationMs { get; init; } = RoomRuntimeState.DefaultSummaryDurationMs;
        public int ScoreboardRevealIntervalMs { get; init; } = ScoreCalculator.DefaultRevealStepIntervalMs;
    }

    private sealed class RoundConfigDbRow
    {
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

    internal sealed record PlayerDbRow(Guid PlayerId, string DisplayName, int TotalScore, bool IsRegistered);

    public static async Task<RoomDbRow> LoadRoomOrThrowAsync(
        NpgsqlConnection connection,
        string roomCode,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                room_code AS RoomCode,
                host_user_id AS HostUserId,
                host_token_hash AS HostTokenHash,
                display_token_hash AS DisplayTokenHash,
                status AS Status,
                current_round_number AS CurrentRoundNumber,
                total_rounds AS TotalRounds,
                songs_per_round AS SongsPerRound,
                scoring_mode AS ScoringMode,
                current_game_round_number AS CurrentGameRoundNumber,
                current_song_number AS CurrentSongNumber,
                provider_type AS ProviderType,
                external_playlist_id AS ExternalPlaylistId,
                playlist_track_ids AS PlaylistTrackIds,
                end_song_early_enabled AS EndSongEarlyEnabled,
                auto_advance_enabled AS AutoAdvanceEnabled,
                summary_duration_ms AS SummaryDurationMs,
                scoreboard_reveal_interval_ms AS ScoreboardRevealIntervalMs
            FROM rooms
            WHERE room_code = @RoomCode;
            """;

        RoomDbRow? room = await connection.QuerySingleOrDefaultAsync<RoomDbRow>(
            new CommandDefinition(sql, new { RoomCode = roomCode }, cancellationToken: cancellationToken));

        return room ?? throw new InvalidOperationException($"Room '{roomCode}' was not found.");
    }

    public static async Task<IReadOnlyList<RoomRoundPlanSpec>> LoadRoundPlansAsync(
        NpgsqlConnection connection,
        string roomCode,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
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
            WHERE room_code = @RoomCode
            ORDER BY game_round_number ASC;
            """;

        IEnumerable<RoundConfigDbRow> rows = await connection.QueryAsync<RoundConfigDbRow>(
            new CommandDefinition(sql, new { RoomCode = roomCode }, cancellationToken: cancellationToken));

        return rows
            .Select(r => new RoomRoundPlanSpec(
                r.GameRoundNumber,
                string.IsNullOrWhiteSpace(r.ProviderType) ? "local" : r.ProviderType.Trim().ToLowerInvariant(),
                r.ExternalPlaylistId,
                r.PlaylistName,
                r.ConfiguredSongsCount,
                r.EffectiveSongsCount,
                r.IsCappedToPlaylist,
                r.PlaylistTrackIds is { Length: > 0 } ? r.PlaylistTrackIds : null,
                r.QueuedTrackIds is { Length: > 0 } ? r.QueuedTrackIds : null))
            .ToArray();
    }

    public static async Task<(IReadOnlyList<PlayerSummaryDto> TopPlayers, int ActiveCount)> LoadRosterAsync(
        NpgsqlConnection connection,
        string roomCode,
        CancellationToken cancellationToken)
    {
        const string topSql = """
            SELECT
                public_player_id AS PlayerId,
                display_name AS DisplayName,
                total_score AS TotalScore,
                (user_id IS NOT NULL) AS IsRegistered
            FROM room_players
            WHERE room_code = @RoomCode
            ORDER BY total_score DESC, LOWER(display_name) ASC, last_seen_utc ASC
            LIMIT 15;
            """;

        const string countSql = """
            SELECT COUNT(*)::int
            FROM room_players
            WHERE room_code = @RoomCode AND is_connected = true;
            """;

        IEnumerable<PlayerDbRow> rows = await connection.QueryAsync<PlayerDbRow>(
            new CommandDefinition(topSql, new { RoomCode = roomCode }, cancellationToken: cancellationToken));
        int activeCount = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(countSql, new { RoomCode = roomCode }, cancellationToken: cancellationToken));

        IReadOnlyList<PlayerSummaryDto> topPlayers = rows
            .Select(r => new PlayerSummaryDto(r.PlayerId, r.DisplayName, r.TotalScore, null, r.IsRegistered))
            .ToArray();

        return (topPlayers, activeCount);
    }

    public static RoomMusicSourceMetadata ToMusicSource(
        RoomDbRow room,
        IReadOnlyList<RoomRoundPlanSpec>? roundPlans = null) =>
        new(
            string.IsNullOrWhiteSpace(room.ProviderType) ? "local" : room.ProviderType.Trim().ToLowerInvariant(),
            room.ExternalPlaylistId,
            room.PlaylistTrackIds is { Length: > 0 } ? room.PlaylistTrackIds : null,
            Math.Max(1, room.SongsPerRound),
            PostgresPersistenceHelpers.ParseScoringMode(room.ScoringMode),
            roundPlans is { Count: > 0 } ? roundPlans : null,
            room.DisplayTokenHash,
            room.EndSongEarlyEnabled,
            room.AutoAdvanceEnabled,
            RoomRuntimeState.ClampSummaryDurationMs(room.SummaryDurationMs),
            ScoreCalculator.AllowedRevealStepIntervalsMs.Contains(room.ScoreboardRevealIntervalMs)
                ? room.ScoreboardRevealIntervalMs
                : ScoreCalculator.DefaultRevealStepIntervalMs);

    public static RoomSyncSnapshotDto BuildSnapshot(
        RoomDbRow room,
        int callerTotalScore,
        IReadOnlyList<PlayerSummaryDto> topPlayers,
        IReadOnlyList<RoomRoundPlanSpec>? roundPlans = null)
    {
        RoomStatus status = PostgresPersistenceHelpers.ParseRoomStatus(room.Status);
        int songsPerRound = Math.Max(1, room.SongsPerRound);
        ScoringMode scoringMode = PostgresPersistenceHelpers.ParseScoringMode(room.ScoringMode);
        RoomRoundPlanSpec? activePlan = roundPlans?.FirstOrDefault(p => p.GameRoundNumber == room.CurrentGameRoundNumber);
        IReadOnlyList<RoomRoundPlanDto>? planDtos = roundPlans is { Count: > 0 }
            ? roundPlans
                .Select(p => new RoomRoundPlanDto(
                    p.GameRoundNumber,
                    p.ProviderType,
                    p.ExternalPlaylistId,
                    p.PlaylistName,
                    p.ConfiguredSongsCount,
                    p.EffectiveSongsCount,
                    p.IsCappedToPlaylist,
                    PlayedSongsCount: 0,
                    IsCompleted: false))
                .ToArray()
            : null;

        return new RoomSyncSnapshotDto(
            room.RoomCode,
            status,
            room.CurrentRoundNumber,
            room.TotalRounds,
            CurrentRoundId: null,
            CurrentTitleMask: null,
            CurrentArtistMask: null,
            ElapsedMs: 0,
            DurationMs: 0,
            HasSolvedTitle: false,
            HasSolvedArtist: false,
            CallerTotalScore: callerTotalScore,
            HostPlaybackProvider: null,
            HostPlaybackUri: null,
            HostStartOffsetMs: null,
            HostLastKnownAudioOffsetMs: null,
            TopPlayers: topPlayers,
            GameRoundNumber: room.CurrentGameRoundNumber,
            SongsPerRound: songsPerRound,
            SongNumber: room.CurrentSongNumber,
            EffectiveSongsInRound: activePlan?.EffectiveSongsCount ?? songsPerRound,
            RoundPlaylistName: activePlan?.PlaylistName,
            ScoringMode: scoringMode,
            RoundPlans: planDtos,
            RoomOptions: new RoomOptionsDto(
                scoringMode,
                room.EndSongEarlyEnabled,
                room.AutoAdvanceEnabled,
                RoomRuntimeState.ClampSummaryDurationMs(room.SummaryDurationMs),
                ScoreCalculator.AllowedRevealStepIntervalsMs.Contains(room.ScoreboardRevealIntervalMs)
                    ? room.ScoreboardRevealIntervalMs
                    : ScoreCalculator.DefaultRevealStepIntervalMs));
    }
}
