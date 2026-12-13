using Musically.API.Contracts;
using Musically.API.Persistence.Shared;
using Npgsql;

using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.RoomState.Postgres;

public sealed class PostgresPlaybackStateStore(NpgsqlDataSource dataSource) : IPlaybackStateStore
{
    public async Task MarkPlaybackStartedAsync(
        string roomCode,
        Guid roundId,
        DateTimeOffset startedAtUtc,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);

        const string sql = """
            UPDATE rounds
            SET started_at_utc = @StartedAtUtc,
                paused_at_utc = NULL
            WHERE round_id = @RoundId
              AND room_code = @RoomCode;

            UPDATE rooms
            SET status = @Status,
                heartbeat_utc = now()
            WHERE room_code = @RoomCode;
            """;

        await PostgresPersistenceHelpers.ExecuteInTransactionAsync(
            dataSource,
            sql,
            new
            {
                RoomCode = normalizedCode,
                RoundId = roundId,
                StartedAtUtc = startedAtUtc.UtcDateTime,
                Status = nameof(RoomStatus.Playing)
            },
            cancellationToken);
    }

    public async Task MarkRoundPausedAsync(
        string roomCode,
        Guid roundId,
        DateTimeOffset pausedAtUtc,
        int lastKnownAudioOffsetMs = 0,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);

        const string sql = """
            UPDATE rounds
            SET paused_at_utc = @PausedAtUtc,
                last_known_audio_offset_ms = @LastKnownAudioOffsetMs
            WHERE round_id = @RoundId
              AND room_code = @RoomCode;

            UPDATE rooms
            SET status = @Status,
                heartbeat_utc = now()
            WHERE room_code = @RoomCode;
            """;

        await PostgresPersistenceHelpers.ExecuteInTransactionAsync(
            dataSource,
            sql,
            new
            {
                RoomCode = normalizedCode,
                RoundId = roundId,
                PausedAtUtc = pausedAtUtc.UtcDateTime,
                LastKnownAudioOffsetMs = Math.Max(0, lastKnownAudioOffsetMs),
                Status = nameof(RoomStatus.Paused)
            },
            cancellationToken);
    }

    public async Task MarkRoundResumedAsync(
        string roomCode,
        Guid roundId,
        int pausedDurationMs,
        int lastKnownAudioOffsetMs,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);

        const string sql = """
            UPDATE rounds
            SET paused_at_utc = NULL,
                paused_duration_ms = @PausedDurationMs,
                last_known_audio_offset_ms = @LastKnownAudioOffsetMs
            WHERE round_id = @RoundId
              AND room_code = @RoomCode;

            UPDATE rooms
            SET status = @Status,
                heartbeat_utc = now()
            WHERE room_code = @RoomCode;
            """;

        await PostgresPersistenceHelpers.ExecuteInTransactionAsync(
            dataSource,
            sql,
            new
            {
                RoomCode = normalizedCode,
                RoundId = roundId,
                PausedDurationMs = Math.Max(0, pausedDurationMs),
                LastKnownAudioOffsetMs = Math.Max(0, lastKnownAudioOffsetMs),
                Status = nameof(RoomStatus.Playing)
            },
            cancellationToken);
    }

    public async Task UpdatePlaybackOffsetAsync(
        string roomCode,
        Guid roundId,
        int driftAdjustmentMs,
        int lastKnownAudioOffsetMs,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);

        const string sql = """
            UPDATE rounds
            SET drift_adjustment_ms = @DriftAdjustmentMs,
                last_known_audio_offset_ms = @LastKnownAudioOffsetMs
            WHERE round_id = @RoundId
              AND room_code = @RoomCode;

            UPDATE rooms
            SET heartbeat_utc = now()
            WHERE room_code = @RoomCode;
            """;

        await PostgresPersistenceHelpers.ExecuteInTransactionAsync(
            dataSource,
            sql,
            new
            {
                RoomCode = normalizedCode,
                RoundId = roundId,
                DriftAdjustmentMs = driftAdjustmentMs,
                LastKnownAudioOffsetMs = Math.Max(0, lastKnownAudioOffsetMs)
            },
            cancellationToken);
    }
}
