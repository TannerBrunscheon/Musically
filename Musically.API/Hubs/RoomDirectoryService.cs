using System.Collections.Concurrent;
using Dapper;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Security;
using Npgsql;

namespace Musically.API.Hubs;

public sealed record RoomRoundPlanSpec(
    int GameRoundNumber,
    string ProviderType,
    string? ExternalPlaylistId,
    string? PlaylistName,
    int ConfiguredSongsCount,
    int EffectiveSongsCount,
    bool IsCappedToPlaylist,
    IReadOnlyList<Guid>? PlaylistTrackIds,
    IReadOnlyList<Guid>? QueuedTrackIds = null);

public sealed record CreateRoomHierarchyOptions(
    int SongsPerRound = 1,
    ScoringMode ScoringMode = ScoringMode.Absolute,
    IReadOnlyList<RoomRoundPlanSpec>? RoundPlans = null,
    bool EndSongEarlyEnabled = true,
    bool AutoAdvanceEnabled = false,
    int SummaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs,
    int ScoreboardRevealIntervalMs = ScoreCalculator.DefaultRevealStepIntervalMs);

public sealed record RoomMusicSourceMetadata(
    string ProviderType,
    string? ExternalPlaylistId,
    IReadOnlyList<Guid>? PlaylistTrackIds,
    int SongsPerRound = 1,
    ScoringMode ScoringMode = ScoringMode.Absolute,
    IReadOnlyList<RoomRoundPlanSpec>? RoundPlans = null,
    string? DisplayTokenHash = null,
    bool EndSongEarlyEnabled = true,
    bool AutoAdvanceEnabled = false,
    int SummaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs,
    int ScoreboardRevealIntervalMs = ScoreCalculator.DefaultRevealStepIntervalMs);

public sealed record PlayerJoinResult(
    RoomSyncSnapshotDto Snapshot,
    int ActivePlayerCount,
    IReadOnlyList<PlayerSummaryDto> TopPlayers,
    Guid CallerPublicPlayerId,
    RoomMusicSourceMetadata? MusicSource = null);

public interface IRoomDirectoryService
{
    Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string ownerInstanceId,
        CancellationToken cancellationToken = default);

    Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string ownerInstanceId,
        string providerType,
        string? externalPlaylistId,
        CancellationToken cancellationToken = default) =>
        CreateRoomAsync(hostUserId, hostName, totalRounds, ownerInstanceId, cancellationToken);

    Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string ownerInstanceId,
        string providerType,
        string? externalPlaylistId,
        IReadOnlyList<Guid>? playlistTrackIds,
        CancellationToken cancellationToken = default) =>
        CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            ownerInstanceId,
            providerType,
            externalPlaylistId,
            cancellationToken);

    Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string ownerInstanceId,
        string providerType,
        string? externalPlaylistId,
        IReadOnlyList<Guid>? playlistTrackIds,
        CreateRoomHierarchyOptions? hierarchyOptions,
        CancellationToken cancellationToken = default) =>
        CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            ownerInstanceId,
            providerType,
            externalPlaylistId,
            playlistTrackIds,
            cancellationToken);

    Task<RoomSyncSnapshotDto> JoinRoomAsHostAsync(
        string roomCode,
        string hostToken,
        Guid callerUserId,
        CancellationToken cancellationToken = default);

    async Task<(RoomSyncSnapshotDto Snapshot, RoomMusicSourceMetadata MusicSource)> JoinRoomAsHostWithMetadataAsync(
        string roomCode,
        string hostToken,
        Guid callerUserId,
        CancellationToken cancellationToken = default)
    {
        RoomSyncSnapshotDto snapshot = await JoinRoomAsHostAsync(roomCode, hostToken, callerUserId, cancellationToken);
        return (snapshot, new RoomMusicSourceMetadata("local", null, null));
    }

    Task<(CreateRoomResultDto Credentials, RoomSyncSnapshotDto Snapshot)> RecoverHostTokenAsync(
        string roomCode,
        Guid callerUserId,
        CancellationToken cancellationToken = default);

    async Task<(CreateRoomResultDto Credentials, RoomSyncSnapshotDto Snapshot, RoomMusicSourceMetadata MusicSource)> RecoverHostTokenWithMetadataAsync(
        string roomCode,
        Guid callerUserId,
        CancellationToken cancellationToken = default)
    {
        (CreateRoomResultDto credentials, RoomSyncSnapshotDto snapshot) =
            await RecoverHostTokenAsync(roomCode, callerUserId, cancellationToken);
        return (credentials, snapshot, new RoomMusicSourceMetadata("local", null, null));
    }

    Task<PlayerJoinResult> JoinRoomAsPlayerAsync(
        string roomCode,
        string playerSessionId,
        Guid? userId,
        string displayName,
        CancellationToken cancellationToken = default);

    Task<RoomPlayersPageDto> GetRoomPlayersPageAsync(
        string roomCode,
        Guid callerUserId,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new RoomPlayersPageDto(
            GameGroupNames.NormalizeRoomCode(roomCode),
            0,
            1,
            Math.Clamp(pageSize, 1, 50),
            1,
            []));

    Task<(RoomSyncSnapshotDto Snapshot, RoomMusicSourceMetadata MusicSource)> JoinRoomAsDisplayWithMetadataAsync(
        string roomCode,
        string displayToken,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("Stage display access is not supported by this room directory.");

    Task<RoomPlayersPageDto> GetDisplayPlayersPageAsync(
        string roomCode,
        string displayToken,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("Stage display access is not supported by this room directory.");

    Task UpdateDisplayTokenHashAsync(
        string roomCode,
        string displayTokenHash,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    Task UpdateRoomOptionsAsync(
        RoomOptionsPersistenceRequest options,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    Task RecordKickedPlayerAsync(
        string roomCode,
        string playerSessionId,
        Guid? userId,
        CancellationToken cancellationToken = default) =>
        Task.CompletedTask;
}

/// <summary>
/// PostgreSQL-backed room and player roster directory used during room lifecycle and reconnects
/// (never invoked on tick or guess hot paths).
/// </summary>
public sealed class PostgresRoomDirectoryService(NpgsqlDataSource dataSource) : IRoomDirectoryService
{
    private sealed class RoomDbRow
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

    private sealed record UpsertedPlayerRow(Guid PublicPlayerId, int TotalScore);

    private sealed record PlayerDbRow(
        Guid PlayerId,
        string DisplayName,
        int TotalScore,
        bool IsRegistered);

    public Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string ownerInstanceId,
        CancellationToken cancellationToken = default) =>
        CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            ownerInstanceId,
            providerType: "local",
            externalPlaylistId: null,
            playlistTrackIds: null,
            cancellationToken);

    public Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string ownerInstanceId,
        string providerType,
        string? externalPlaylistId,
        CancellationToken cancellationToken = default) =>
        CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            ownerInstanceId,
            providerType,
            externalPlaylistId,
            playlistTrackIds: null,
            cancellationToken);

    public Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string ownerInstanceId,
        string providerType,
        string? externalPlaylistId,
        IReadOnlyList<Guid>? playlistTrackIds,
        CancellationToken cancellationToken = default) =>
        CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            ownerInstanceId,
            providerType,
            externalPlaylistId,
            playlistTrackIds,
            hierarchyOptions: null,
            cancellationToken);

    public async Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string ownerInstanceId,
        string providerType,
        string? externalPlaylistId,
        IReadOnlyList<Guid>? playlistTrackIds,
        CreateRoomHierarchyOptions? hierarchyOptions,
        CancellationToken cancellationToken = default)
    {
        string sanitizedHostName = NormalizeDisplayName(hostName, "Host");
        int clampedRounds = GameGroupNames.ClampTotalRounds(totalRounds);
        int clampedSongsPerRound = GameGroupNames.ClampSongsPerRound(hierarchyOptions?.SongsPerRound ?? 1);
        ScoringMode scoringMode = hierarchyOptions?.ScoringMode ?? Contracts.ScoringMode.Absolute;
        bool endSongEarlyEnabled = hierarchyOptions?.EndSongEarlyEnabled ?? true;
        bool autoAdvanceEnabled = hierarchyOptions?.AutoAdvanceEnabled ?? false;
        int summaryDurationMs = RoomRuntimeState.ClampSummaryDurationMs(
            hierarchyOptions?.SummaryDurationMs ?? RoomRuntimeState.DefaultSummaryDurationMs);
        int scoreboardRevealIntervalMs = ScoreCalculator.ValidateRevealStepIntervalMs(
            hierarchyOptions?.ScoreboardRevealIntervalMs ?? ScoreCalculator.DefaultRevealStepIntervalMs);
        string normalizedProvider = string.IsNullOrWhiteSpace(providerType)
            ? "local"
            : providerType.Trim().ToLowerInvariant();
        string? normalizedPlaylistId = string.IsNullOrWhiteSpace(externalPlaylistId)
            ? null
            : externalPlaylistId.Trim();
        Guid[]? playlistArray = playlistTrackIds is { Count: > 0 }
            ? playlistTrackIds.Distinct().ToArray()
            : null;
        string hostToken = SecurityGuards.GenerateHostToken();
        string hostTokenHash = SecurityGuards.HashHostToken(hostToken);
        string displayToken = SecurityGuards.GenerateHostToken();
        string displayTokenHash = SecurityGuards.HashHostToken(displayToken);

        const string insertSql = """
            INSERT INTO rooms (
                room_code, host_user_id, host_name, host_token_hash, display_token_hash, status,
                current_round_number, total_rounds, songs_per_round, scoring_mode,
                current_game_round_number, current_song_number,
                owner_instance_id, heartbeat_utc,
                provider_type, external_playlist_id, playlist_track_ids,
                end_song_early_enabled, auto_advance_enabled, summary_duration_ms, scoreboard_reveal_interval_ms
            ) VALUES (
                @RoomCode, @HostUserId, @HostName, @HostTokenHash, @DisplayTokenHash, @Status,
                0, @TotalRounds, @SongsPerRound, @ScoringMode,
                0, 0,
                @OwnerInstanceId, now(),
                @ProviderType, @ExternalPlaylistId, @PlaylistTrackIds,
                @EndSongEarlyEnabled, @AutoAdvanceEnabled, @SummaryDurationMs, @ScoreboardRevealIntervalMs
            )
            ON CONFLICT (room_code) DO NOTHING
            RETURNING room_code;
            """;

        const string insertRoundConfigSql = """
            INSERT INTO game_round_configs (
                room_code, game_round_number, provider_type, external_playlist_id,
                playlist_name, configured_songs_count, effective_songs_count,
                is_capped_to_playlist, playlist_track_ids, queued_track_ids
            ) VALUES (
                @RoomCode, @GameRoundNumber, @ProviderType, @ExternalPlaylistId,
                @PlaylistName, @ConfiguredSongsCount, @EffectiveSongsCount,
                @IsCappedToPlaylist, @PlaylistTrackIds, @QueuedTrackIds
            );
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);

        for (int attempt = 0; attempt < 8; attempt++)
        {
            string roomCode = GameGroupNames.GenerateRoomCode();
            await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);
            string? inserted = await connection.ExecuteScalarAsync<string?>(
                new CommandDefinition(
                    insertSql,
                    new
                    {
                        RoomCode = roomCode,
                        HostUserId = hostUserId,
                        HostName = sanitizedHostName,
                        HostTokenHash = hostTokenHash,
                        DisplayTokenHash = displayTokenHash,
                        Status = nameof(RoomStatus.Lobby),
                        TotalRounds = clampedRounds,
                        SongsPerRound = clampedSongsPerRound,
                        ScoringMode = scoringMode.ToString(),
                        OwnerInstanceId = ownerInstanceId,
                        ProviderType = normalizedProvider,
                        ExternalPlaylistId = normalizedPlaylistId,
                        PlaylistTrackIds = playlistArray,
                        EndSongEarlyEnabled = endSongEarlyEnabled,
                        AutoAdvanceEnabled = autoAdvanceEnabled,
                        SummaryDurationMs = summaryDurationMs,
                        ScoreboardRevealIntervalMs = scoreboardRevealIntervalMs
                    },
                    transaction: transaction,
                    cancellationToken: cancellationToken));

            if (!string.IsNullOrEmpty(inserted))
            {
                if (hierarchyOptions?.RoundPlans is { Count: > 0 } roundPlans)
                {
                    foreach (RoomRoundPlanSpec plan in roundPlans)
                    {
                        Guid[]? planTracks = plan.PlaylistTrackIds is { Count: > 0 }
                            ? plan.PlaylistTrackIds.Distinct().ToArray()
                            : null;
                        Guid[]? queuedTracks = plan.QueuedTrackIds is { Count: > 0 }
                            ? plan.QueuedTrackIds.ToArray()
                            : null;
                        await connection.ExecuteAsync(
                            new CommandDefinition(
                                insertRoundConfigSql,
                                new
                                {
                                    RoomCode = inserted,
                                    plan.GameRoundNumber,
                                    ProviderType = string.IsNullOrWhiteSpace(plan.ProviderType)
                                        ? normalizedProvider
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
                                    PlaylistTrackIds = planTracks,
                                    QueuedTrackIds = queuedTracks
                                },
                                transaction: transaction,
                                cancellationToken: cancellationToken));
                    }
                }

                await transaction.CommitAsync(cancellationToken);
                return new CreateRoomResultDto(inserted, hostToken, displayToken);
            }

            await transaction.RollbackAsync(cancellationToken);
        }

        throw new InvalidOperationException("Failed to allocate a unique room code.");
    }

    public async Task<RoomSyncSnapshotDto> JoinRoomAsHostAsync(
        string roomCode,
        string hostToken,
        Guid callerUserId,
        CancellationToken cancellationToken = default) =>
        (await JoinRoomAsHostWithMetadataAsync(roomCode, hostToken, callerUserId, cancellationToken)).Snapshot;

    public async Task<(RoomSyncSnapshotDto Snapshot, RoomMusicSourceMetadata MusicSource)> JoinRoomAsHostWithMetadataAsync(
        string roomCode,
        string hostToken,
        Guid callerUserId,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = ValidateRoomCodeOrThrow(roomCode);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);

        RoomDbRow room = await LoadRoomOrThrowAsync(connection, normalizedCode, cancellationToken);
        if (room.HostUserId != callerUserId ||
            !SecurityGuards.VerifyHostToken(hostToken, room.HostTokenHash))
        {
            throw new InvalidOperationException("Invalid host credentials for this room.");
        }

        (IReadOnlyList<PlayerSummaryDto> topPlayers, _) = await LoadRosterAsync(connection, normalizedCode, cancellationToken);
        IReadOnlyList<RoomRoundPlanSpec> roundPlans = await LoadRoundPlansAsync(connection, normalizedCode, cancellationToken);
        return (BuildSnapshot(room, callerTotalScore: 0, topPlayers, roundPlans), ToMusicSource(room, roundPlans));
    }

    public async Task<(CreateRoomResultDto Credentials, RoomSyncSnapshotDto Snapshot)> RecoverHostTokenAsync(
        string roomCode,
        Guid callerUserId,
        CancellationToken cancellationToken = default)
    {
        (CreateRoomResultDto credentials, RoomSyncSnapshotDto snapshot, _) =
            await RecoverHostTokenWithMetadataAsync(roomCode, callerUserId, cancellationToken);
        return (credentials, snapshot);
    }

    public async Task<(CreateRoomResultDto Credentials, RoomSyncSnapshotDto Snapshot, RoomMusicSourceMetadata MusicSource)> RecoverHostTokenWithMetadataAsync(
        string roomCode,
        Guid callerUserId,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = ValidateRoomCodeOrThrow(roomCode);
        string newHostToken = SecurityGuards.GenerateHostToken();
        string newHash = SecurityGuards.HashHostToken(newHostToken);

        const string updateSql = """
            UPDATE rooms
            SET host_token_hash = @NewHash,
                heartbeat_utc = now()
            WHERE room_code = @RoomCode
              AND host_user_id = @CallerUserId
            RETURNING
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
                scoreboard_reveal_interval_ms AS ScoreboardRevealIntervalMs;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        RoomDbRow? room = await connection.QuerySingleOrDefaultAsync<RoomDbRow>(
            new CommandDefinition(
                updateSql,
                new { NewHash = newHash, RoomCode = normalizedCode, CallerUserId = callerUserId },
                cancellationToken: cancellationToken));

        if (room is null)
        {
            throw new InvalidOperationException("Room not found or caller is not the room host.");
        }

        (IReadOnlyList<PlayerSummaryDto> topPlayers, _) = await LoadRosterAsync(connection, normalizedCode, cancellationToken);
        IReadOnlyList<RoomRoundPlanSpec> roundPlans = await LoadRoundPlansAsync(connection, normalizedCode, cancellationToken);
        return (
            new CreateRoomResultDto(room.RoomCode, newHostToken),
            BuildSnapshot(room, callerTotalScore: 0, topPlayers, roundPlans),
            ToMusicSource(room, roundPlans));
    }

    internal static string ValidatePlayerSessionIdOrThrow(string? playerSessionId)
    {
        string trimmed = playerSessionId?.Trim() ?? string.Empty;
        if (!SecurityGuards.IsValidUuidV4(trimmed))
        {
            throw new ArgumentException("playerSessionId must be a valid UUIDv4.", nameof(playerSessionId));
        }

        return trimmed.ToLowerInvariant();
    }

    public async Task<PlayerJoinResult> JoinRoomAsPlayerAsync(
        string roomCode,
        string playerSessionId,
        Guid? userId,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = ValidateRoomCodeOrThrow(roomCode);
        string normalizedSessionId = ValidatePlayerSessionIdOrThrow(playerSessionId);

        string sanitizedName = NormalizeDisplayName(displayName, "Player");
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);

        RoomDbRow room = await LoadRoomOrThrowAsync(connection, normalizedCode, cancellationToken);

        const string checkKickedSql = """
            SELECT EXISTS (
                SELECT 1
                FROM room_kicked_players
                WHERE room_code = @RoomCode
                  AND (player_session_id = @PlayerSessionId
                       OR (@UserId IS NOT NULL AND user_id = @UserId))
            );
            """;

        bool isKicked = await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(
                checkKickedSql,
                new { RoomCode = normalizedCode, PlayerSessionId = normalizedSessionId, UserId = userId },
                cancellationToken: cancellationToken));

        if (isKicked)
        {
            throw new InvalidOperationException("Removed from room");
        }

        const string checkOwnerSql = """
            SELECT user_id
            FROM users
            WHERE lower(display_name) = lower(@DisplayName)
            LIMIT 1;
            """;

        Guid? registeredOwnerId = await connection.ExecuteScalarAsync<Guid?>(
            new CommandDefinition(checkOwnerSql, new { DisplayName = sanitizedName }, cancellationToken: cancellationToken));

        if (registeredOwnerId is Guid ownerId && ownerId != userId)
        {
            throw new InvalidOperationException($"Username '{sanitizedName}' is reserved by a registered player.");
        }

        const string checkRoomDuplicateSql = """
            SELECT EXISTS (
                SELECT 1
                FROM room_players
                WHERE room_code = @RoomCode
                  AND lower(display_name) = lower(@DisplayName)
                  AND player_session_id <> @PlayerSessionId
            );
            """;

        bool duplicateInRoom = await connection.ExecuteScalarAsync<bool>(
            new CommandDefinition(
                checkRoomDuplicateSql,
                new { RoomCode = normalizedCode, DisplayName = sanitizedName, PlayerSessionId = normalizedSessionId },
                cancellationToken: cancellationToken));

        if (duplicateInRoom)
        {
            throw new InvalidOperationException($"Username '{sanitizedName}' is already taken in this room.");
        }

        const string upsertPlayerSql = """
            INSERT INTO room_players (room_code, player_session_id, user_id, display_name, is_connected, last_seen_utc)
            VALUES (@RoomCode, @PlayerSessionId, @UserId, @DisplayName, true, now())
            ON CONFLICT (room_code, player_session_id) DO UPDATE
            SET display_name = EXCLUDED.display_name,
                user_id = COALESCE(room_players.user_id, EXCLUDED.user_id),
                is_connected = true,
                last_seen_utc = now()
            RETURNING public_player_id AS PublicPlayerId, total_score AS TotalScore;
            """;

        UpsertedPlayerRow upserted;
        try
        {
            upserted = await connection.QuerySingleAsync<UpsertedPlayerRow>(
                new CommandDefinition(
                    upsertPlayerSql,
                    new
                    {
                        RoomCode = normalizedCode,
                        PlayerSessionId = normalizedSessionId,
                        UserId = userId,
                        DisplayName = sanitizedName
                    },
                    cancellationToken: cancellationToken));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new InvalidOperationException($"Username '{sanitizedName}' is already taken in this room.", ex);
        }

        (IReadOnlyList<PlayerSummaryDto> topPlayers, int activeCount) =
            await LoadRosterAsync(connection, normalizedCode, cancellationToken);
        IReadOnlyList<RoomRoundPlanSpec> roundPlans = await LoadRoundPlansAsync(connection, normalizedCode, cancellationToken);

        RoomSyncSnapshotDto snapshot = BuildSnapshot(room, upserted.TotalScore, topPlayers, roundPlans);
        return new PlayerJoinResult(snapshot, activeCount, topPlayers, upserted.PublicPlayerId, ToMusicSource(room, roundPlans));
    }

    private static RoomMusicSourceMetadata ToMusicSource(
        RoomDbRow room,
        IReadOnlyList<RoomRoundPlanSpec>? roundPlans = null) =>
        new(
            string.IsNullOrWhiteSpace(room.ProviderType) ? "local" : room.ProviderType.Trim().ToLowerInvariant(),
            room.ExternalPlaylistId,
            room.PlaylistTrackIds is { Length: > 0 } ? room.PlaylistTrackIds : null,
            Math.Max(1, room.SongsPerRound),
            ParseScoringMode(room.ScoringMode),
            roundPlans is { Count: > 0 } ? roundPlans : null,
            room.DisplayTokenHash,
            room.EndSongEarlyEnabled,
            room.AutoAdvanceEnabled,
            RoomRuntimeState.ClampSummaryDurationMs(room.SummaryDurationMs),
            ScoreCalculator.AllowedRevealStepIntervalsMs.Contains(room.ScoreboardRevealIntervalMs)
                ? room.ScoreboardRevealIntervalMs
                : ScoreCalculator.DefaultRevealStepIntervalMs);

    private static ScoringMode ParseScoringMode(string? raw) =>
        Enum.TryParse(raw, ignoreCase: true, out ScoringMode parsed)
            ? parsed
            : ScoringMode.Absolute;

    private static async Task<IReadOnlyList<RoomRoundPlanSpec>> LoadRoundPlansAsync(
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

    private static async Task<RoomDbRow> LoadRoomOrThrowAsync(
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

    private static async Task<(IReadOnlyList<PlayerSummaryDto> TopPlayers, int ActiveCount)> LoadRosterAsync(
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

    public async Task<RoomPlayersPageDto> GetRoomPlayersPageAsync(
        string roomCode,
        Guid callerUserId,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = ValidateRoomCodeOrThrow(roomCode);
        int clampedPageSize = Math.Clamp(pageSize, 1, 50);

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        RoomDbRow room = await LoadRoomOrThrowAsync(connection, normalizedCode, cancellationToken);
        if (room.HostUserId != callerUserId)
        {
            throw new InvalidOperationException("Room not found or caller is not the room host.");
        }

        const string totalSql = """
            SELECT COUNT(*)::int
            FROM room_players
            WHERE room_code = @RoomCode
              AND is_connected = true;
            """;

        return await QueryConnectedPlayersPageAsync(connection, normalizedCode, page, clampedPageSize, totalSql, cancellationToken);
    }

    public async Task<(RoomSyncSnapshotDto Snapshot, RoomMusicSourceMetadata MusicSource)> JoinRoomAsDisplayWithMetadataAsync(
        string roomCode,
        string displayToken,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = ValidateRoomCodeOrThrow(roomCode);
        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);

        RoomDbRow room = await LoadRoomOrThrowAsync(connection, normalizedCode, cancellationToken);
        if (!SecurityGuards.VerifyHostToken(displayToken, room.DisplayTokenHash))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        (IReadOnlyList<PlayerSummaryDto> topPlayers, _) = await LoadRosterAsync(connection, normalizedCode, cancellationToken);
        IReadOnlyList<RoomRoundPlanSpec> roundPlans = await LoadRoundPlansAsync(connection, normalizedCode, cancellationToken);
        return (BuildSnapshot(room, callerTotalScore: 0, topPlayers, roundPlans), ToMusicSource(room, roundPlans));
    }

    public async Task<RoomPlayersPageDto> GetDisplayPlayersPageAsync(
        string roomCode,
        string displayToken,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = ValidateRoomCodeOrThrow(roomCode);
        int clampedPageSize = Math.Clamp(pageSize, 1, 50);

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        RoomDbRow room = await LoadRoomOrThrowAsync(connection, normalizedCode, cancellationToken);
        if (!SecurityGuards.VerifyHostToken(displayToken, room.DisplayTokenHash))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        const string totalSql = """
            SELECT COUNT(*)::int
            FROM room_players
            WHERE room_code = @RoomCode
              AND is_connected = true;
            """;

        return await QueryConnectedPlayersPageAsync(connection, normalizedCode, page, clampedPageSize, totalSql, cancellationToken);
    }

    public async Task UpdateDisplayTokenHashAsync(
        string roomCode,
        string displayTokenHash,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = ValidateRoomCodeOrThrow(roomCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayTokenHash);

        const string sql = """
            UPDATE rooms
            SET display_token_hash = @DisplayTokenHash,
                heartbeat_utc = now()
            WHERE room_code = @RoomCode;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(
            new CommandDefinition(
                sql,
                new { RoomCode = normalizedCode, DisplayTokenHash = displayTokenHash },
                cancellationToken: cancellationToken));
    }

    private static async Task<RoomPlayersPageDto> QueryConnectedPlayersPageAsync(
        NpgsqlConnection connection,
        string normalizedCode,
        int page,
        int clampedPageSize,
        string totalSql,
        CancellationToken cancellationToken)
    {
        int totalCount = await connection.ExecuteScalarAsync<int>(
            new CommandDefinition(totalSql, new { RoomCode = normalizedCode }, cancellationToken: cancellationToken));

        int totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)clampedPageSize));
        int clampedPage = Math.Clamp(page, 1, totalPages);
        int offset = (clampedPage - 1) * clampedPageSize;

        const string pageSql = """
            SELECT
                public_player_id AS PlayerId,
                display_name AS DisplayName,
                total_score AS TotalScore,
                (user_id IS NOT NULL) AS IsRegistered
            FROM room_players
            WHERE room_code = @RoomCode
              AND is_connected = true
            ORDER BY total_score DESC, LOWER(display_name) ASC, last_seen_utc ASC, public_player_id ASC
            LIMIT @PageSize OFFSET @Offset;
            """;

        IEnumerable<PlayerDbRow> rows = await connection.QueryAsync<PlayerDbRow>(
            new CommandDefinition(
                pageSql,
                new { RoomCode = normalizedCode, PageSize = clampedPageSize, Offset = offset },
                cancellationToken: cancellationToken));

        IReadOnlyList<PlayerSummaryDto> players = rows
            .Select(r => new PlayerSummaryDto(r.PlayerId, r.DisplayName, r.TotalScore, null, r.IsRegistered))
            .ToArray();

        return new RoomPlayersPageDto(normalizedCode, totalCount, clampedPage, clampedPageSize, totalPages, players);
    }

    internal static RoomPlayersPageDto BuildPageFromSortedRoster(
        string roomCode,
        IReadOnlyList<PlayerSummaryDto> sortedAllPlayers,
        int page,
        int pageSize)
    {
        int clampedPageSize = Math.Clamp(pageSize, 1, 50);
        int totalCount = sortedAllPlayers.Count;
        int totalPages = Math.Max(1, (int)Math.Ceiling(totalCount / (double)clampedPageSize));
        int clampedPage = Math.Clamp(page, 1, totalPages);
        int skip = (clampedPage - 1) * clampedPageSize;

        IReadOnlyList<PlayerSummaryDto> pageSlice = sortedAllPlayers
            .Skip(skip)
            .Take(clampedPageSize)
            .ToArray();

        return new RoomPlayersPageDto(roomCode, totalCount, clampedPage, clampedPageSize, totalPages, pageSlice);
    }

    internal static string ValidateRoomCodeOrThrow(string? roomCode)
    {
        string normalized = GameGroupNames.NormalizeRoomCode(roomCode);
        if (!GameGroupNames.IsValidRoomCode(normalized))
        {
            throw new ArgumentException("Invalid room code format.", nameof(roomCode));
        }

        return normalized;
    }

    internal static string NormalizeDisplayName(string? value, string fallback)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        string trimmed = value.Trim();
        return trimmed.Length <= 40 ? trimmed : trimmed[..40];
    }

    private static RoomSyncSnapshotDto BuildSnapshot(
        RoomDbRow room,
        int callerTotalScore,
        IReadOnlyList<PlayerSummaryDto> topPlayers,
        IReadOnlyList<RoomRoundPlanSpec>? roundPlans = null)
    {
        RoomStatus status = Enum.TryParse(room.Status, ignoreCase: true, out RoomStatus parsed)
            ? parsed
            : RoomStatus.Lobby;
        int songsPerRound = Math.Max(1, room.SongsPerRound);
        ScoringMode scoringMode = ParseScoringMode(room.ScoringMode);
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

/// <summary>
/// Development/test fallback directory active only when no PostgreSQL connection string is configured.
/// Preserves all token hashing, UUIDv4, and public-ID invariants for WebApplicationFactory tests.
/// </summary>
public sealed class InMemoryRoomDirectoryService : IRoomDirectoryService
{
    private sealed class RoomEntry
    {
        public required string RoomCode { get; init; }
        public required Guid HostUserId { get; init; }
        public required string HostTokenHash { get; set; }
        public string? DisplayTokenHash { get; set; }
        public required int TotalRounds { get; init; }
        public int SongsPerRound { get; init; } = 1;
        public ScoringMode ScoringMode { get; set; } = ScoringMode.Absolute;
        public bool EndSongEarlyEnabled { get; set; } = true;
        public bool AutoAdvanceEnabled { get; set; }
        public int SummaryDurationMs { get; set; } = RoomRuntimeState.DefaultSummaryDurationMs;
        public int ScoreboardRevealIntervalMs { get; set; } = ScoreCalculator.DefaultRevealStepIntervalMs;
        public string ProviderType { get; init; } = "local";
        public string? ExternalPlaylistId { get; init; }
        public IReadOnlyList<Guid>? PlaylistTrackIds { get; init; }
        public IReadOnlyList<RoomRoundPlanSpec>? RoundPlans { get; init; }
        public ConcurrentDictionary<string, PlayerEntry> Players { get; } = new(StringComparer.Ordinal);
        public HashSet<string> KickedSessionIds { get; } = new(StringComparer.Ordinal);
        public HashSet<Guid> KickedUserIds { get; } = [];
    }

    private sealed class PlayerEntry
    {
        public Guid PublicPlayerId { get; } = Guid.NewGuid();
        public required string DisplayName { get; set; }
        public Guid? UserId { get; set; }
        public int TotalScore { get; set; }
    }

    private readonly ConcurrentDictionary<string, RoomEntry> _rooms = new(StringComparer.Ordinal);

    public Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string ownerInstanceId,
        CancellationToken cancellationToken = default) =>
        CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            ownerInstanceId,
            providerType: "local",
            externalPlaylistId: null,
            playlistTrackIds: null,
            cancellationToken);

    public Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string ownerInstanceId,
        string providerType,
        string? externalPlaylistId,
        CancellationToken cancellationToken = default) =>
        CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            ownerInstanceId,
            providerType,
            externalPlaylistId,
            playlistTrackIds: null,
            cancellationToken);

    public Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string ownerInstanceId,
        string providerType,
        string? externalPlaylistId,
        IReadOnlyList<Guid>? playlistTrackIds,
        CancellationToken cancellationToken = default) =>
        CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            ownerInstanceId,
            providerType,
            externalPlaylistId,
            playlistTrackIds,
            hierarchyOptions: null,
            cancellationToken);

    public Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string ownerInstanceId,
        string providerType,
        string? externalPlaylistId,
        IReadOnlyList<Guid>? playlistTrackIds,
        CreateRoomHierarchyOptions? hierarchyOptions,
        CancellationToken cancellationToken = default)
    {
        _ = hostName;
        _ = ownerInstanceId;
        cancellationToken.ThrowIfCancellationRequested();

        int clamped = GameGroupNames.ClampTotalRounds(totalRounds);
        int clampedSongsPerRound = GameGroupNames.ClampSongsPerRound(hierarchyOptions?.SongsPerRound ?? 1);
        ScoringMode scoringMode = hierarchyOptions?.ScoringMode ?? ScoringMode.Absolute;
        bool endSongEarlyEnabled = hierarchyOptions?.EndSongEarlyEnabled ?? true;
        bool autoAdvanceEnabled = hierarchyOptions?.AutoAdvanceEnabled ?? false;
        int summaryDurationMs = RoomRuntimeState.ClampSummaryDurationMs(
            hierarchyOptions?.SummaryDurationMs ?? RoomRuntimeState.DefaultSummaryDurationMs);
        int scoreboardRevealIntervalMs = ScoreCalculator.ValidateRevealStepIntervalMs(
            hierarchyOptions?.ScoreboardRevealIntervalMs ?? ScoreCalculator.DefaultRevealStepIntervalMs);
        string normalizedProvider = string.IsNullOrWhiteSpace(providerType)
            ? "local"
            : providerType.Trim().ToLowerInvariant();
        string? normalizedPlaylistId = string.IsNullOrWhiteSpace(externalPlaylistId)
            ? null
            : externalPlaylistId.Trim();
        IReadOnlyList<Guid>? distinctTrackIds = playlistTrackIds is { Count: > 0 }
            ? playlistTrackIds.Distinct().ToArray()
            : null;
        string hostToken = SecurityGuards.GenerateHostToken();
        string hash = SecurityGuards.HashHostToken(hostToken);
        string displayToken = SecurityGuards.GenerateHostToken();
        string displayTokenHash = SecurityGuards.HashHostToken(displayToken);

        for (int attempt = 0; attempt < 8; attempt++)
        {
            string code = GameGroupNames.GenerateRoomCode();
            RoomEntry entry = new()
            {
                RoomCode = code,
                HostUserId = hostUserId,
                HostTokenHash = hash,
                DisplayTokenHash = displayTokenHash,
                TotalRounds = clamped,
                SongsPerRound = clampedSongsPerRound,
                ScoringMode = scoringMode,
                EndSongEarlyEnabled = endSongEarlyEnabled,
                AutoAdvanceEnabled = autoAdvanceEnabled,
                SummaryDurationMs = summaryDurationMs,
                ScoreboardRevealIntervalMs = scoreboardRevealIntervalMs,
                ProviderType = normalizedProvider,
                ExternalPlaylistId = normalizedPlaylistId,
                PlaylistTrackIds = distinctTrackIds,
                RoundPlans = hierarchyOptions?.RoundPlans is { Count: > 0 } plans
                    ? [.. plans]
                    : null
            };

            if (_rooms.TryAdd(code, entry))
            {
                return Task.FromResult(new CreateRoomResultDto(code, hostToken, displayToken));
            }
        }

        throw new InvalidOperationException("Failed to allocate a unique room code.");
    }

    public Task<RoomSyncSnapshotDto> JoinRoomAsHostAsync(
        string roomCode,
        string hostToken,
        Guid callerUserId,
        CancellationToken cancellationToken = default)
    {
        RoomEntry room = RequireAuthorizedHostRoom(roomCode, hostToken, callerUserId);
        _ = cancellationToken;
        return Task.FromResult(BuildSnapshot(room, 0));
    }

    public Task<(RoomSyncSnapshotDto Snapshot, RoomMusicSourceMetadata MusicSource)> JoinRoomAsHostWithMetadataAsync(
        string roomCode,
        string hostToken,
        Guid callerUserId,
        CancellationToken cancellationToken = default)
    {
        RoomEntry room = RequireAuthorizedHostRoom(roomCode, hostToken, callerUserId);
        _ = cancellationToken;
        return Task.FromResult((BuildSnapshot(room, 0), ToMusicSource(room)));
    }

    public Task<(CreateRoomResultDto Credentials, RoomSyncSnapshotDto Snapshot)> RecoverHostTokenAsync(
        string roomCode,
        Guid callerUserId,
        CancellationToken cancellationToken = default)
    {
        (CreateRoomResultDto credentials, RoomSyncSnapshotDto snapshot, _) =
            RecoverHostTokenWithMetadataCore(roomCode, callerUserId, cancellationToken);
        return Task.FromResult((credentials, snapshot));
    }

    public Task<(CreateRoomResultDto Credentials, RoomSyncSnapshotDto Snapshot, RoomMusicSourceMetadata MusicSource)> RecoverHostTokenWithMetadataAsync(
        string roomCode,
        Guid callerUserId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(RecoverHostTokenWithMetadataCore(roomCode, callerUserId, cancellationToken));

    private (CreateRoomResultDto Credentials, RoomSyncSnapshotDto Snapshot, RoomMusicSourceMetadata MusicSource) RecoverHostTokenWithMetadataCore(
        string roomCode,
        Guid callerUserId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
        if (!_rooms.TryGetValue(normalized, out RoomEntry? room) || room.HostUserId != callerUserId)
        {
            throw new InvalidOperationException("Room not found or caller is not the room host.");
        }

        string newToken = SecurityGuards.GenerateHostToken();
        room.HostTokenHash = SecurityGuards.HashHostToken(newToken);
        return (new CreateRoomResultDto(room.RoomCode, newToken), BuildSnapshot(room, 0), ToMusicSource(room));
    }

    private RoomEntry RequireAuthorizedHostRoom(string roomCode, string hostToken, Guid callerUserId)
    {
        string normalized = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
        if (!_rooms.TryGetValue(normalized, out RoomEntry? room) ||
            room.HostUserId != callerUserId ||
            !SecurityGuards.VerifyHostToken(hostToken, room.HostTokenHash))
        {
            throw new InvalidOperationException("Invalid host credentials for this room.");
        }

        return room;
    }

    private static RoomMusicSourceMetadata ToMusicSource(RoomEntry room) =>
        new(
            room.ProviderType,
            room.ExternalPlaylistId,
            room.PlaylistTrackIds,
            room.SongsPerRound,
            room.ScoringMode,
            room.RoundPlans,
            room.DisplayTokenHash,
            room.EndSongEarlyEnabled,
            room.AutoAdvanceEnabled,
            room.SummaryDurationMs,
            room.ScoreboardRevealIntervalMs);

    private static RoomSyncSnapshotDto BuildSnapshot(
        RoomEntry room,
        int callerTotalScore,
        IReadOnlyList<PlayerSummaryDto>? topPlayers = null)
    {
        IReadOnlyList<PlayerSummaryDto> roster = topPlayers ?? GameGroupNames.CapTopPlayers(
            room.Players.Values.Select(p =>
                new PlayerSummaryDto(p.PublicPlayerId, p.DisplayName, p.TotalScore, null, p.UserId.HasValue)));

        IReadOnlyList<RoomRoundPlanDto>? planDtos = room.RoundPlans is { Count: > 0 }
            ? room.RoundPlans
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
            RoomStatus.Lobby,
            0,
            room.TotalRounds,
            null,
            null,
            null,
            0,
            0,
            false,
            false,
            callerTotalScore,
            null,
            null,
            null,
            null,
            roster,
            GameRoundNumber: 0,
            SongsPerRound: room.SongsPerRound,
            SongNumber: 0,
            EffectiveSongsInRound: room.RoundPlans?.FirstOrDefault()?.EffectiveSongsCount ?? room.SongsPerRound,
            RoundPlaylistName: room.RoundPlans?.FirstOrDefault()?.PlaylistName,
            ScoringMode: room.ScoringMode,
            RoundPlans: planDtos,
            RoomOptions: new RoomOptionsDto(
                room.ScoringMode,
                room.EndSongEarlyEnabled,
                room.AutoAdvanceEnabled,
                room.SummaryDurationMs,
                room.ScoreboardRevealIntervalMs));
    }

    public Task<PlayerJoinResult> JoinRoomAsPlayerAsync(
        string roomCode,
        string playerSessionId,
        Guid? userId,
        string displayName,
        CancellationToken cancellationToken = default)
    {
        string normalized = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
        string normalizedSessionId = PostgresRoomDirectoryService.ValidatePlayerSessionIdOrThrow(playerSessionId);

        if (!_rooms.TryGetValue(normalized, out RoomEntry? room))
        {
            throw new InvalidOperationException($"Room '{normalized}' was not found.");
        }

        string sanitizedName = PostgresRoomDirectoryService.NormalizeDisplayName(displayName, "Player");
        lock (room)
        {
            if (room.KickedSessionIds.Contains(normalizedSessionId) ||
                (userId.HasValue && room.KickedUserIds.Contains(userId.Value)))
            {
                throw new InvalidOperationException("Removed from room");
            }

            bool takenByOther = room.Players.Any(kv =>
                !string.Equals(kv.Key, normalizedSessionId, StringComparison.Ordinal) &&
                string.Equals(kv.Value.DisplayName, sanitizedName, StringComparison.OrdinalIgnoreCase));
            if (takenByOther)
            {
                throw new InvalidOperationException($"Username '{sanitizedName}' is already taken in this room.");
            }

            PlayerEntry player = room.Players.AddOrUpdate(
                normalizedSessionId,
                _ => new PlayerEntry { DisplayName = sanitizedName, UserId = userId },
                (_, existing) =>
                {
                    existing.DisplayName = sanitizedName;
                    existing.UserId ??= userId;
                    return existing;
                });

            IReadOnlyList<PlayerSummaryDto> topPlayers = GameGroupNames.CapTopPlayers(
                room.Players.Values.Select(p =>
                    new PlayerSummaryDto(p.PublicPlayerId, p.DisplayName, p.TotalScore, null, p.UserId.HasValue)));

            RoomSyncSnapshotDto snapshot = BuildSnapshot(room, player.TotalScore, topPlayers);
            return Task.FromResult(new PlayerJoinResult(snapshot, room.Players.Count, topPlayers, player.PublicPlayerId, ToMusicSource(room)));
        }
    }

    public Task<RoomPlayersPageDto> GetRoomPlayersPageAsync(
        string roomCode,
        Guid callerUserId,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
        if (!_rooms.TryGetValue(normalized, out RoomEntry? room) || room.HostUserId != callerUserId)
        {
            throw new InvalidOperationException("Room not found or caller is not the room host.");
        }

        lock (room)
        {
            IReadOnlyList<PlayerSummaryDto> ordered = room.Players.Values
                .OrderByDescending(p => p.TotalScore)
                .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.PublicPlayerId)
                .Select(p => new PlayerSummaryDto(p.PublicPlayerId, p.DisplayName, p.TotalScore, null, p.UserId.HasValue))
                .ToArray();

            return Task.FromResult(PostgresRoomDirectoryService.BuildPageFromSortedRoster(
                room.RoomCode,
                ordered,
                page,
                pageSize));
        }
    }

    public Task<(RoomSyncSnapshotDto Snapshot, RoomMusicSourceMetadata MusicSource)> JoinRoomAsDisplayWithMetadataAsync(
        string roomCode,
        string displayToken,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
        if (!_rooms.TryGetValue(normalized, out RoomEntry? room))
        {
            throw new InvalidOperationException($"Room '{normalized}' was not found.");
        }

        if (!SecurityGuards.VerifyHostToken(displayToken, room.DisplayTokenHash))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        return Task.FromResult((BuildSnapshot(room, 0), ToMusicSource(room)));
    }

    public Task<RoomPlayersPageDto> GetDisplayPlayersPageAsync(
        string roomCode,
        string displayToken,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
        if (!_rooms.TryGetValue(normalized, out RoomEntry? room))
        {
            throw new InvalidOperationException($"Room '{normalized}' was not found.");
        }

        if (!SecurityGuards.VerifyHostToken(displayToken, room.DisplayTokenHash))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        lock (room)
        {
            IReadOnlyList<PlayerSummaryDto> ordered = room.Players.Values
                .OrderByDescending(p => p.TotalScore)
                .ThenBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(p => p.PublicPlayerId)
                .Select(p => new PlayerSummaryDto(p.PublicPlayerId, p.DisplayName, p.TotalScore, null, p.UserId.HasValue))
                .ToArray();

            return Task.FromResult(PostgresRoomDirectoryService.BuildPageFromSortedRoster(
                room.RoomCode,
                ordered,
                page,
                pageSize));
        }
    }

    public Task UpdateDisplayTokenHashAsync(
        string roomCode,
        string displayTokenHash,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
        if (_rooms.TryGetValue(normalized, out RoomEntry? room))
        {
            room.DisplayTokenHash = displayTokenHash;
        }

        return Task.CompletedTask;
    }

    public Task UpdateRoomOptionsAsync(
        RoomOptionsPersistenceRequest options,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(options.RoomCode);
        if (_rooms.TryGetValue(normalized, out RoomEntry? room))
        {
            lock (room)
            {
                room.ScoringMode = options.ScoringMode;
                room.EndSongEarlyEnabled = options.EndSongEarlyEnabled;
                room.AutoAdvanceEnabled = options.AutoAdvanceEnabled;
                room.SummaryDurationMs = RoomRuntimeState.ClampSummaryDurationMs(options.SummaryDurationMs);
                room.ScoreboardRevealIntervalMs = ScoreCalculator.ValidateRevealStepIntervalMs(options.ScoreboardRevealIntervalMs);
            }
        }

        return Task.CompletedTask;
    }

    public Task RecordKickedPlayerAsync(
        string roomCode,
        string playerSessionId,
        Guid? userId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalized = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
        string normalizedSid = PostgresRoomDirectoryService.ValidatePlayerSessionIdOrThrow(playerSessionId);
        if (_rooms.TryGetValue(normalized, out RoomEntry? room))
        {
            lock (room)
            {
                room.KickedSessionIds.Add(normalizedSid);
                if (userId.HasValue)
                {
                    room.KickedUserIds.Add(userId.Value);
                }
                room.Players.TryRemove(normalizedSid, out _);
            }
        }

        return Task.CompletedTask;
    }
}
