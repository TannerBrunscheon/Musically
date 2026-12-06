using System.Collections.Concurrent;
using Dapper;
using Musically.API.Contracts;
using Musically.API.Security;
using Npgsql;

namespace Musically.API.Hubs;

public sealed record PlayerJoinResult(
    RoomSyncSnapshotDto Snapshot,
    int ActivePlayerCount,
    IReadOnlyList<PlayerSummaryDto> TopPlayers,
    Guid CallerPublicPlayerId);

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

    Task<RoomSyncSnapshotDto> JoinRoomAsHostAsync(
        string roomCode,
        string hostToken,
        Guid callerUserId,
        CancellationToken cancellationToken = default);

    Task<(CreateRoomResultDto Credentials, RoomSyncSnapshotDto Snapshot)> RecoverHostTokenAsync(
        string roomCode,
        Guid callerUserId,
        CancellationToken cancellationToken = default);

    Task<PlayerJoinResult> JoinRoomAsPlayerAsync(
        string roomCode,
        string playerSessionId,
        Guid? userId,
        string displayName,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// PostgreSQL-backed room and player roster directory used during room lifecycle and reconnects
/// (never invoked on tick or guess hot paths).
/// </summary>
public sealed class PostgresRoomDirectoryService(NpgsqlDataSource dataSource) : IRoomDirectoryService
{
    private sealed record RoomDbRow(
        string RoomCode,
        Guid HostUserId,
        string HostTokenHash,
        string Status,
        int CurrentRoundNumber,
        int TotalRounds);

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
            cancellationToken);

    public async Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string ownerInstanceId,
        string providerType,
        string? externalPlaylistId,
        CancellationToken cancellationToken = default)
    {
        string sanitizedHostName = NormalizeDisplayName(hostName, "Host");
        int clampedRounds = GameGroupNames.ClampTotalRounds(totalRounds);
        string normalizedProvider = string.IsNullOrWhiteSpace(providerType)
            ? "local"
            : providerType.Trim().ToLowerInvariant();
        string? normalizedPlaylistId = string.IsNullOrWhiteSpace(externalPlaylistId)
            ? null
            : externalPlaylistId.Trim();
        string hostToken = SecurityGuards.GenerateHostToken();
        string hostTokenHash = SecurityGuards.HashHostToken(hostToken);

        const string insertSql = """
            INSERT INTO rooms (
                room_code, host_user_id, host_name, host_token_hash, status,
                current_round_number, total_rounds, owner_instance_id, heartbeat_utc,
                provider_type, external_playlist_id
            ) VALUES (
                @RoomCode, @HostUserId, @HostName, @HostTokenHash, @Status,
                0, @TotalRounds, @OwnerInstanceId, now(),
                @ProviderType, @ExternalPlaylistId
            )
            ON CONFLICT (room_code) DO NOTHING
            RETURNING room_code;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);

        for (int attempt = 0; attempt < 8; attempt++)
        {
            string roomCode = GameGroupNames.GenerateRoomCode();
            string? inserted = await connection.ExecuteScalarAsync<string?>(
                new CommandDefinition(
                    insertSql,
                    new
                    {
                        RoomCode = roomCode,
                        HostUserId = hostUserId,
                        HostName = sanitizedHostName,
                        HostTokenHash = hostTokenHash,
                        Status = nameof(RoomStatus.Lobby),
                        TotalRounds = clampedRounds,
                        OwnerInstanceId = ownerInstanceId,
                        ProviderType = normalizedProvider,
                        ExternalPlaylistId = normalizedPlaylistId
                    },
                    cancellationToken: cancellationToken));

            if (!string.IsNullOrEmpty(inserted))
            {
                return new CreateRoomResultDto(inserted, hostToken);
            }
        }

        throw new InvalidOperationException("Failed to allocate a unique room code.");
    }

    public async Task<RoomSyncSnapshotDto> JoinRoomAsHostAsync(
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
        return BuildSnapshot(room, callerTotalScore: 0, topPlayers);
    }

    public async Task<(CreateRoomResultDto Credentials, RoomSyncSnapshotDto Snapshot)> RecoverHostTokenAsync(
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
                status AS Status,
                current_round_number AS CurrentRoundNumber,
                total_rounds AS TotalRounds;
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
        return (new CreateRoomResultDto(room.RoomCode, newHostToken), BuildSnapshot(room, callerTotalScore: 0, topPlayers));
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

        UpsertedPlayerRow upserted = await connection.QuerySingleAsync<UpsertedPlayerRow>(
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

        (IReadOnlyList<PlayerSummaryDto> topPlayers, int activeCount) =
            await LoadRosterAsync(connection, normalizedCode, cancellationToken);

        RoomSyncSnapshotDto snapshot = BuildSnapshot(room, upserted.TotalScore, topPlayers);
        return new PlayerJoinResult(snapshot, activeCount, topPlayers, upserted.PublicPlayerId);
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
                status AS Status,
                current_round_number AS CurrentRoundNumber,
                total_rounds AS TotalRounds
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
        IReadOnlyList<PlayerSummaryDto> topPlayers)
    {
        RoomStatus status = Enum.TryParse(room.Status, ignoreCase: true, out RoomStatus parsed)
            ? parsed
            : RoomStatus.Lobby;

        return new RoomSyncSnapshotDto(
            room.RoomCode,
            status,
            room.CurrentRoundNumber,
            room.TotalRounds,
            CurrentRoundId: null,
            CurrentMask: null,
            ElapsedMs: 0,
            DurationMs: 0,
            HasSolvedCurrentRound: false,
            CallerTotalScore: callerTotalScore,
            HostPlaybackProvider: null,
            HostPlaybackUri: null,
            HostStartOffsetMs: null,
            HostLastKnownAudioOffsetMs: null,
            TopPlayers: topPlayers);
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
        public required int TotalRounds { get; init; }
        public string ProviderType { get; init; } = "local";
        public string? ExternalPlaylistId { get; init; }
        public ConcurrentDictionary<string, PlayerEntry> Players { get; } = new(StringComparer.Ordinal);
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
            cancellationToken);

    public Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string ownerInstanceId,
        string providerType,
        string? externalPlaylistId,
        CancellationToken cancellationToken = default)
    {
        _ = hostName;
        _ = ownerInstanceId;
        cancellationToken.ThrowIfCancellationRequested();

        int clamped = GameGroupNames.ClampTotalRounds(totalRounds);
        string normalizedProvider = string.IsNullOrWhiteSpace(providerType)
            ? "local"
            : providerType.Trim().ToLowerInvariant();
        string? normalizedPlaylistId = string.IsNullOrWhiteSpace(externalPlaylistId)
            ? null
            : externalPlaylistId.Trim();
        string hostToken = SecurityGuards.GenerateHostToken();
        string hash = SecurityGuards.HashHostToken(hostToken);

        for (int attempt = 0; attempt < 8; attempt++)
        {
            string code = GameGroupNames.GenerateRoomCode();
            RoomEntry entry = new()
            {
                RoomCode = code,
                HostUserId = hostUserId,
                HostTokenHash = hash,
                TotalRounds = clamped,
                ProviderType = normalizedProvider,
                ExternalPlaylistId = normalizedPlaylistId
            };

            if (_rooms.TryAdd(code, entry))
            {
                return Task.FromResult(new CreateRoomResultDto(code, hostToken));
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
        string normalized = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
        if (!_rooms.TryGetValue(normalized, out RoomEntry? room) ||
            room.HostUserId != callerUserId ||
            !SecurityGuards.VerifyHostToken(hostToken, room.HostTokenHash))
        {
            throw new InvalidOperationException("Invalid host credentials for this room.");
        }

        return Task.FromResult(BuildSnapshot(room, 0));
    }

    public Task<(CreateRoomResultDto Credentials, RoomSyncSnapshotDto Snapshot)> RecoverHostTokenAsync(
        string roomCode,
        Guid callerUserId,
        CancellationToken cancellationToken = default)
    {
        string normalized = PostgresRoomDirectoryService.ValidateRoomCodeOrThrow(roomCode);
        if (!_rooms.TryGetValue(normalized, out RoomEntry? room) || room.HostUserId != callerUserId)
        {
            throw new InvalidOperationException("Room not found or caller is not the room host.");
        }

        string newToken = SecurityGuards.GenerateHostToken();
        room.HostTokenHash = SecurityGuards.HashHostToken(newToken);
        return Task.FromResult((new CreateRoomResultDto(room.RoomCode, newToken), BuildSnapshot(room, 0)));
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
        return Task.FromResult(new PlayerJoinResult(snapshot, room.Players.Count, topPlayers, player.PublicPlayerId));
    }

    private static RoomSyncSnapshotDto BuildSnapshot(
        RoomEntry room,
        int callerTotalScore,
        IReadOnlyList<PlayerSummaryDto>? topPlayers = null)
    {
        IReadOnlyList<PlayerSummaryDto> roster = topPlayers ?? GameGroupNames.CapTopPlayers(
            room.Players.Values.Select(p =>
                new PlayerSummaryDto(p.PublicPlayerId, p.DisplayName, p.TotalScore, null, p.UserId.HasValue)));

        return new RoomSyncSnapshotDto(
            room.RoomCode,
            RoomStatus.Lobby,
            0,
            room.TotalRounds,
            null,
            null,
            0,
            0,
            false,
            callerTotalScore,
            null,
            null,
            null,
            null,
            roster);
    }
}
