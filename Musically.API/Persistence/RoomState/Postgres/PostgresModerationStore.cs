using Musically.API.Game;
using Dapper;
using Musically.API.Persistence.Shared;
using Npgsql;

using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.RoomState.Postgres;

public sealed class PostgresModerationStore(NpgsqlDataSource dataSource) : IModerationStore
{
    public async Task PersistScoreAdjustmentAsync(
        ScoreAdjustmentPersistenceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(request.RoomCode);

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

        const string insertAuditSql = """
            INSERT INTO room_score_adjustments (
                room_code, player_session_id, public_player_id, game_round_number,
                delta_points, resulting_round_score, reason, adjusted_by_user_id
            ) VALUES (
                @RoomCode, @PlayerSessionId, @PublicPlayerId, @GameRoundNumber,
                @DeltaPoints, @ResultingRoundScore, @Reason, @AdjustedByUserId
            );
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(
                insertAuditSql,
                new
                {
                    RoomCode = normalizedCode,
                    PlayerSessionId = request.TargetPlayerSessionId,
                    PublicPlayerId = request.TargetPublicPlayerId,
                    request.GameRoundNumber,
                    request.DeltaPoints,
                    request.ResultingRoundScore,
                    request.Reason,
                    request.AdjustedByUserId
                },
                transaction: transaction,
                cancellationToken: cancellationToken));

        if (request.UpdateActiveRoundScore)
        {
            const string updateActiveRoundSql = """
                UPDATE room_players
                SET current_round_score = @ResultingRoundScore,
                    last_seen_utc = now()
                WHERE room_code = @RoomCode
                  AND player_session_id = @PlayerSessionId;
                """;

            await connection.ExecuteAsync(
                new CommandDefinition(
                    updateActiveRoundSql,
                    new
                    {
                        RoomCode = normalizedCode,
                        PlayerSessionId = request.TargetPlayerSessionId,
                        request.ResultingRoundScore
                    },
                    transaction: transaction,
                    cancellationToken: cancellationToken));
        }

        const string updateTotalSql = """
            UPDATE room_players
            SET total_score = @TotalScore
            WHERE room_code = @RoomCode
              AND player_session_id = @PlayerSessionId;
            """;

        const string upsertRoundScoreSql = """
            INSERT INTO game_round_player_scores (
                room_code, game_round_number, player_session_id, round_score, game_points_awarded
            ) VALUES (
                @RoomCode, @GameRoundNumber, @PlayerSessionId, @RoundScore, @GamePointsAwarded
            )
            ON CONFLICT (room_code, game_round_number, player_session_id) DO UPDATE
            SET round_score = EXCLUDED.round_score,
                game_points_awarded = EXCLUDED.game_points_awarded;
            """;

        foreach (PlayerScoreSnapshotRecord snap in request.AllPlayerScores)
        {
            await connection.ExecuteAsync(
                new CommandDefinition(
                    updateTotalSql,
                    new { RoomCode = normalizedCode, snap.PlayerSessionId, snap.TotalScore },
                    transaction: transaction,
                    cancellationToken: cancellationToken));

            if (request.PersistRoundSummaryScores)
            {
                await connection.ExecuteAsync(
                    new CommandDefinition(
                        upsertRoundScoreSql,
                        new
                        {
                            RoomCode = normalizedCode,
                            request.GameRoundNumber,
                            snap.PlayerSessionId,
                            RoundScore = snap.CurrentRoundScore,
                            snap.GamePointsAwarded
                        },
                        transaction: transaction,
                        cancellationToken: cancellationToken));
            }
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task PersistPlayerKickAsync(
        KickPlayerPersistenceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(request.RoomCode);

        await using NpgsqlConnection connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction transaction = await connection.BeginTransactionAsync(cancellationToken);

        const string upsertKickSql = """
            INSERT INTO room_kicked_players (
                room_code, player_session_id, public_player_id, user_id,
                display_name, kicked_by_user_id, reason
            ) VALUES (
                @RoomCode, @PlayerSessionId, @PublicPlayerId, @UserId,
                @DisplayName, @KickedByUserId, @Reason
            )
            ON CONFLICT (room_code, player_session_id) DO UPDATE
            SET user_id = COALESCE(room_kicked_players.user_id, EXCLUDED.user_id),
                reason = EXCLUDED.reason,
                kicked_at_utc = now();
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(
                upsertKickSql,
                new
                {
                    RoomCode = normalizedCode,
                    PlayerSessionId = request.TargetPlayerSessionId,
                    PublicPlayerId = request.TargetPublicPlayerId,
                    UserId = request.TargetUserId,
                    DisplayName = request.TargetDisplayName,
                    request.KickedByUserId,
                    request.Reason
                },
                transaction: transaction,
                cancellationToken: cancellationToken));

        const string deletePlayerSql = """
            DELETE FROM room_players
            WHERE room_code = @RoomCode
              AND player_session_id = @PlayerSessionId;

            DELETE FROM game_round_player_scores
            WHERE room_code = @RoomCode
              AND player_session_id = @PlayerSessionId;
            """;

        await connection.ExecuteAsync(
            new CommandDefinition(
                deletePlayerSql,
                new { RoomCode = normalizedCode, PlayerSessionId = request.TargetPlayerSessionId },
                transaction: transaction,
                cancellationToken: cancellationToken));

        const string updateTotalSql = """
            UPDATE room_players
            SET total_score = @TotalScore
            WHERE room_code = @RoomCode
              AND player_session_id = @PlayerSessionId;
            """;

        foreach ((string sid, int totalScore) in request.RemainingTotalScores)
        {
            await connection.ExecuteAsync(
                new CommandDefinition(
                    updateTotalSql,
                    new { RoomCode = normalizedCode, PlayerSessionId = sid, TotalScore = totalScore },
                    transaction: transaction,
                    cancellationToken: cancellationToken));
        }

        const string upsertRoundScoreSql = """
            INSERT INTO game_round_player_scores (
                room_code, game_round_number, player_session_id, round_score, game_points_awarded
            ) VALUES (
                @RoomCode, @GameRoundNumber, @PlayerSessionId, @RoundScore, @GamePointsAwarded
            )
            ON CONFLICT (room_code, game_round_number, player_session_id) DO UPDATE
            SET round_score = EXCLUDED.round_score,
                game_points_awarded = EXCLUDED.game_points_awarded;
            """;

        foreach ((int roundNum, PlayerScoreSnapshotRecord snap) in request.RemainingRoundSnapshots)
        {
            await connection.ExecuteAsync(
                new CommandDefinition(
                    upsertRoundScoreSql,
                    new
                    {
                        RoomCode = normalizedCode,
                        GameRoundNumber = roundNum,
                        snap.PlayerSessionId,
                        RoundScore = snap.CurrentRoundScore,
                        snap.GamePointsAwarded
                    },
                    transaction: transaction,
                    cancellationToken: cancellationToken));
        }

        await transaction.CommitAsync(cancellationToken);
    }
}
