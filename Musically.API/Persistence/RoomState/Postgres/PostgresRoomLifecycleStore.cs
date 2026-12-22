using Dapper;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Persistence.Shared;
using Npgsql;

using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.RoomState.Postgres;

public sealed class PostgresRoomLifecycleStore(NpgsqlDataSource dataSource) : IRoomLifecycleStore
{
    public async Task<RoomStatus?> GetRoomStatusAsync(
        string roomCode,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);

        const string sql = """
            SELECT status
            FROM rooms
            WHERE room_code = @RoomCode
            LIMIT 1;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        string? rawStatus = await connection.QuerySingleOrDefaultAsync<string?>(
            new CommandDefinition(sql, new { RoomCode = normalizedCode }, cancellationToken: cancellationToken));

        return string.IsNullOrWhiteSpace(rawStatus)
            ? null
            : PostgresPersistenceHelpers.ParseRoomStatus(rawStatus);
    }

    public async Task<IReadOnlyList<string>> GetOpenRoomCodesByHostAsync(
        Guid hostUserId,
        CancellationToken cancellationToken = default)
    {
        if (hostUserId == Guid.Empty)
        {
            return [];
        }

        const string sql = """
            SELECT room_code
            FROM rooms
            WHERE host_user_id = @HostUserId
              AND status NOT IN ('Finished', '5')
            ORDER BY heartbeat_utc DESC, room_code ASC;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        return (await connection.QueryAsync<string>(
            new CommandDefinition(sql, new { HostUserId = hostUserId }, cancellationToken: cancellationToken))).ToArray();
    }

    public async Task FinishRoomAsync(
        string roomCode,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);

        const string sql = """
            UPDATE rooms
            SET status = @Status,
                heartbeat_utc = now()
            WHERE room_code = @RoomCode;

            UPDATE rounds
            SET ended_at_utc = now()
            WHERE room_code = @RoomCode
              AND started_at_utc IS NOT NULL
              AND ended_at_utc IS NULL;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(
            new CommandDefinition(
                sql,
                new
                {
                    RoomCode = normalizedCode,
                    Status = nameof(RoomStatus.Finished)
                },
                cancellationToken: cancellationToken));
    }

    public async Task UpdateHeartbeatAsync(
        string roomCode,
        string ownerInstanceId,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerInstanceId);

        const string sql = """
            UPDATE rooms
            SET heartbeat_utc = now(),
                owner_instance_id = @OwnerInstanceId
            WHERE room_code = @RoomCode;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(
            new CommandDefinition(
                sql,
                new
                {
                    RoomCode = normalizedCode,
                    OwnerInstanceId = ownerInstanceId.Trim()
                },
                cancellationToken: cancellationToken));
    }

    public async Task UpdateHeartbeatsAsync(
        IReadOnlyCollection<string> roomCodes,
        string ownerInstanceId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(roomCodes);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerInstanceId);

        string[] normalizedCodes = roomCodes
            .Select(RoomInputGuards.ValidateRoomCodeOrThrow)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (normalizedCodes.Length == 0)
        {
            return;
        }

        const string sql = """
            UPDATE rooms
            SET heartbeat_utc = now(),
                owner_instance_id = @OwnerInstanceId
            WHERE room_code = ANY(@RoomCodes);
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(
            new CommandDefinition(
                sql,
                new
                {
                    RoomCodes = normalizedCodes,
                    OwnerInstanceId = ownerInstanceId.Trim()
                },
                cancellationToken: cancellationToken));
    }

    public async Task UpdateDisplayTokenHashAsync(
        string roomCode,
        string displayTokenHash,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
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
                new
                {
                    RoomCode = normalizedCode,
                    DisplayTokenHash = displayTokenHash
                },
                cancellationToken: cancellationToken));
    }

    public async Task UpdateRoomOptionsAsync(
        RoomOptionsPersistenceRequest options,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(options.RoomCode);

        const string sql = """
            UPDATE rooms
            SET scoring_mode = @ScoringMode,
                end_song_early_enabled = @EndSongEarlyEnabled,
                auto_advance_enabled = @AutoAdvanceEnabled,
                summary_duration_ms = @SummaryDurationMs,
                scoreboard_reveal_interval_ms = @ScoreboardRevealIntervalMs,
                heartbeat_utc = now()
            WHERE room_code = @RoomCode;
            """;

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await connection.ExecuteAsync(
            new CommandDefinition(
                sql,
                new
                {
                    RoomCode = normalizedCode,
                    ScoringMode = options.ScoringMode.ToString(),
                    options.EndSongEarlyEnabled,
                    options.AutoAdvanceEnabled,
                    SummaryDurationMs = RoomOptionsNormalizer.ClampSummaryDurationMs(options.SummaryDurationMs),
                    ScoreboardRevealIntervalMs = ScoreCalculator.ValidateRevealStepIntervalMs(options.ScoreboardRevealIntervalMs)
                },
                cancellationToken: cancellationToken));
    }
}
