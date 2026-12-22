using System.Text.Json;
using System.Text.Json.Serialization;
using Dapper;
using Musically.API.Contracts;
using Musically.API.Game.Leagues;
using Npgsql;

namespace Musically.API.Persistence.Leagues.Postgres;

internal sealed class PostgresSeasonRosterSync(NpgsqlDataSource dataSource)
{
    public async Task<bool> RegisterRosterEntityAsync(
        LeagueDetailDto league,
        Guid seasonId,
        LeagueEntityType entityType,
        Guid entityId,
        string entityName,
        bool isSoloEntity,
        IReadOnlyList<SeasonRosterMemberDto> members,
        CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        int? status = await conn.ExecuteScalarAsync<int?>(
            new CommandDefinition(
                "SELECT status FROM seasons WHERE league_id = @LeagueId AND season_id = @SeasonId;",
                new { league.LeagueId, SeasonId = seasonId },
                cancellationToken: cancellationToken));

        if (!status.HasValue || status.Value == (int)SeasonStatus.Archived)
        {
            return false;
        }

        await conn.ExecuteAsync(
            new CommandDefinition(
                """
                INSERT INTO season_rosters (season_id, entity_type, entity_id, entity_name, is_solo_entity, members_json, status, updated_at_utc)
                VALUES (@SeasonId, @EntityType, @EntityId, @EntityName, @IsSoloEntity, @MembersJson::jsonb, 0, now())
                ON CONFLICT (season_id, entity_type, entity_id) DO UPDATE SET
                    entity_name = EXCLUDED.entity_name,
                    is_solo_entity = EXCLUDED.is_solo_entity,
                    members_json = EXCLUDED.members_json,
                    status = 0,
                    updated_at_utc = now();
                """,
                new
                {
                    SeasonId = seasonId,
                    EntityType = (int)entityType,
                    EntityId = entityId,
                    EntityName = entityName,
                    IsSoloEntity = isSoloEntity,
                    MembersJson = JsonSerializer.Serialize(members, PostgresSeasonRowMappers.JsonOptions)
                },
                cancellationToken: cancellationToken));

        return true;
    }

    public async Task SyncOpenSeasonRosterForTeamAsync(
        Guid leagueId,
        Guid teamId,
        CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        Guid? openSeasonId = await conn.ExecuteScalarAsync<Guid?>(
            new CommandDefinition(
                "SELECT season_id FROM seasons WHERE league_id = @LeagueId AND status IN (0, 1) LIMIT 1;",
                new { LeagueId = leagueId },
                cancellationToken: cancellationToken));

        if (!openSeasonId.HasValue)
        {
            return;
        }

        await SyncSingleTeamToSeasonTxAsync(conn, tx: null, leagueId, openSeasonId.Value, teamId, cancellationToken);
    }

    public async Task<Guid?> AttachAndLockOnMatchCompletedAsync(
        LeagueDetailDto league,
        string roomCode,
        bool countsTowardStandings,
        IReadOnlyList<LeagueMatchResultFact> facts,
        CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(cancellationToken);

        PostgresSeasonRowMappers.SeasonRow? open = await conn.QuerySingleOrDefaultAsync<PostgresSeasonRowMappers.SeasonRow>(
            new CommandDefinition(
                """
                SELECT season_id AS SeasonId, league_id AS LeagueId, season_number AS SeasonNumber,
                       name AS Name, status AS Status, rules_json::text AS RulesJson,
                       rules_locked_at_utc AS RulesLockedAtUtc
                FROM seasons
                WHERE league_id = @LeagueId AND status IN (0, 1)
                LIMIT 1
                FOR UPDATE;
                """,
                new { league.LeagueId },
                tx,
                cancellationToken: cancellationToken));

        if (open is null)
        {
            return null;
        }

        await conn.ExecuteAsync(
            new CommandDefinition(
                "UPDATE league_match_results SET season_id = @SeasonId WHERE league_id = @LeagueId AND room_code = @RoomCode AND season_id IS NULL;",
                new { open.SeasonId, league.LeagueId, RoomCode = roomCode },
                tx,
                cancellationToken: cancellationToken));

        await conn.ExecuteAsync(
            new CommandDefinition(
                "UPDATE rooms SET season_id = @SeasonId WHERE room_code = @RoomCode AND season_id IS NULL;",
                new { open.SeasonId, RoomCode = roomCode },
                tx,
                cancellationToken: cancellationToken));

        if (countsTowardStandings && (!open.RulesLockedAtUtc.HasValue || open.Status == (int)SeasonStatus.RegistrationOpen))
        {
            await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    UPDATE seasons
                    SET status = 1,
                        activated_at_utc = COALESCE(activated_at_utc, now()),
                        rules_locked_at_utc = COALESCE(rules_locked_at_utc, now())
                    WHERE season_id = @SeasonId;
                    """,
                    new { open.SeasonId },
                    tx,
                    cancellationToken: cancellationToken));
        }

        if (league.Settings.LeagueAutoEnroll)
        {
            foreach (LeagueMatchResultFact fact in facts)
            {
                if (fact.EntityType == LeagueEntityType.Team)
                {
                    await SyncSingleTeamToSeasonTxAsync(conn, tx, league.LeagueId, open.SeasonId, fact.EntityId, cancellationToken);
                }
                else
                {
                    await conn.ExecuteAsync(
                        new CommandDefinition(
                            """
                            INSERT INTO season_rosters (season_id, entity_type, entity_id, entity_name, is_solo_entity, members_json, status, updated_at_utc)
                            VALUES (@SeasonId, 0, @EntityId, @EntityName, true, '[]'::jsonb, 0, now())
                            ON CONFLICT (season_id, entity_type, entity_id) DO UPDATE SET
                                entity_name = EXCLUDED.entity_name,
                                updated_at_utc = now();
                            """,
                            new { open.SeasonId, fact.EntityId, fact.EntityName },
                            tx,
                            cancellationToken: cancellationToken));
                }
            }
        }

        await tx.CommitAsync(cancellationToken);
        return open.SeasonId;
    }

    public async Task<bool> SetMatchVoidedAsync(
        Guid leagueId,
        string roomCode,
        bool isVoided,
        string? reason,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        int affected = await conn.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE league_match_results
                SET is_voided = @IsVoided,
                    void_reason = CASE WHEN @IsVoided THEN NULLIF(@Reason, '') ELSE NULL END,
                    voided_by_user_id = CASE WHEN @IsVoided THEN @ActorUserId ELSE NULL END,
                    voided_at_utc = CASE WHEN @IsVoided THEN now() ELSE NULL END
                WHERE league_id = @LeagueId
                  AND upper(room_code) = upper(@RoomCode);
                """,
                new
                {
                    LeagueId = leagueId,
                    RoomCode = roomCode,
                    IsVoided = isVoided,
                    Reason = (reason ?? string.Empty).Trim(),
                    ActorUserId = actorUserId
                },
                cancellationToken: cancellationToken));

        return affected > 0;
    }


    internal static async Task SeedCarryOverRosterAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        LeagueDetailDto league,
        Guid seasonId,
        CancellationToken ct)
    {
        if (league.Settings.CompetitionFormat == CompetitionFormat.Teams)
        {
            await SyncAllActiveTeamsToSeasonTxAsync(conn, tx, league.LeagueId, seasonId, ct);
        }
    }

    internal static async Task SyncAllActiveTeamsToSeasonTxAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        Guid leagueId,
        Guid seasonId,
        CancellationToken ct)
    {
        Guid[] teamIds = (await conn.QueryAsync<Guid>(
            new CommandDefinition(
                "SELECT team_id FROM league_teams WHERE league_id = @LeagueId AND is_archived = false;",
                new { LeagueId = leagueId },
                tx,
                cancellationToken: ct))).ToArray();

        foreach (Guid teamId in teamIds)
        {
            await SyncSingleTeamToSeasonTxAsync(conn, tx, leagueId, seasonId, teamId, ct);
        }
    }

    internal static async Task SyncSingleTeamToSeasonTxAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        Guid leagueId,
        Guid seasonId,
        Guid teamId,
        CancellationToken ct)
    {
        PostgresSeasonRowMappers.TeamSyncRow? team = await conn.QuerySingleOrDefaultAsync<PostgresSeasonRowMappers.TeamSyncRow>(
            new CommandDefinition(
                "SELECT team_id AS TeamId, name AS Name, is_solo_entity AS IsSoloEntity, is_archived AS IsArchived FROM league_teams WHERE league_id = @LeagueId AND team_id = @TeamId;",
                new { LeagueId = leagueId, TeamId = teamId },
                tx,
                cancellationToken: ct));

        if (team is null)
        {
            return;
        }

        if (team.IsArchived)
        {
            await conn.ExecuteAsync(
                new CommandDefinition(
                    "UPDATE season_rosters SET status = 1, members_json = '[]'::jsonb, updated_at_utc = now() WHERE season_id = @SeasonId AND entity_type = 1 AND entity_id = @TeamId;",
                    new { SeasonId = seasonId, TeamId = teamId },
                    tx,
                    cancellationToken: ct));
            return;
        }

        IEnumerable<PostgresSeasonRowMappers.TeamMemberSyncRow> memberRows = await conn.QueryAsync<PostgresSeasonRowMappers.TeamMemberSyncRow>(
            new CommandDefinition(
                """
                SELECT tm.user_id AS UserId, u.display_name AS DisplayName, tm.role AS Role, tm.joined_at_utc AS JoinedAtUtc
                FROM league_team_members tm
                INNER JOIN users u ON u.user_id = tm.user_id
                WHERE tm.team_id = @TeamId
                ORDER BY tm.role ASC, u.display_name ASC;
                """,
                new { TeamId = teamId },
                tx,
                cancellationToken: ct));

        SeasonRosterMemberDto[] members = memberRows
            .Select(m => new SeasonRosterMemberDto(m.UserId, m.DisplayName, (LeagueTeamRole)m.Role, PostgresSeasonRowMappers.ToUtcOffset(m.JoinedAtUtc)))
            .ToArray();

        await conn.ExecuteAsync(
            new CommandDefinition(
                """
                INSERT INTO season_rosters (season_id, entity_type, entity_id, entity_name, is_solo_entity, members_json, status, updated_at_utc)
                VALUES (@SeasonId, 1, @TeamId, @Name, @IsSoloEntity, @MembersJson::jsonb, 0, now())
                ON CONFLICT (season_id, entity_type, entity_id) DO UPDATE SET
                    entity_name = EXCLUDED.entity_name,
                    is_solo_entity = EXCLUDED.is_solo_entity,
                    members_json = EXCLUDED.members_json,
                    status = 0,
                    updated_at_utc = now();
                """,
                new
                {
                    SeasonId = seasonId,
                    TeamId = teamId,
                    team.Name,
                    team.IsSoloEntity,
                    MembersJson = JsonSerializer.Serialize(members, PostgresSeasonRowMappers.JsonOptions)
                },
                tx,
                cancellationToken: ct));
    }

}
