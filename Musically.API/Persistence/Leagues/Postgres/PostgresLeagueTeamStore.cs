using Dapper;
using Musically.API.Contracts;
using Npgsql;

namespace Musically.API.Persistence.Leagues.Postgres;

public sealed class PostgresLeagueTeamStore(NpgsqlDataSource dataSource) : ILeagueTeamStore
{
    public async Task<IReadOnlyList<LeagueTeamDto>> ListTeamsAsync(
        Guid leagueId,
        Guid? viewerUserId,
        bool viewerIsAdmin,
        CancellationToken cancellationToken = default)
    {
        const string teamsSql = """
            SELECT
                team_id AS TeamId,
                league_id AS LeagueId,
                name AS Name,
                captain_user_id AS CaptainUserId,
                join_code AS JoinCode,
                is_archived AS IsArchived,
                is_solo_entity AS IsSoloEntity,
                created_at_utc AS CreatedAtUtc
            FROM league_teams
            WHERE league_id = @LeagueId
              AND is_archived = false
            ORDER BY name ASC, created_at_utc ASC;
            """;

        const string membersSql = """
            SELECT
                tm.team_id AS TeamId,
                tm.user_id AS UserId,
                u.display_name AS DisplayName,
                tm.role AS Role,
                tm.joined_at_utc AS JoinedAtUtc
            FROM league_team_members tm
            INNER JOIN users u ON u.user_id = tm.user_id
            WHERE tm.league_id = @LeagueId
            ORDER BY tm.role ASC, u.display_name ASC;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        List<TeamRow> teamRows = (await conn.QueryAsync<TeamRow>(
            new CommandDefinition(teamsSql, new { LeagueId = leagueId }, cancellationToken: cancellationToken))).ToList();

        if (teamRows.Count == 0)
        {
            return [];
        }

        List<TeamMemberRow> memberRows = (await conn.QueryAsync<TeamMemberRow>(
            new CommandDefinition(membersSql, new { LeagueId = leagueId }, cancellationToken: cancellationToken))).ToList();

        Dictionary<Guid, List<LeagueTeamMemberDto>> membersByTeam = memberRows
            .GroupBy(m => m.TeamId)
            .ToDictionary(
                g => g.Key,
                g => g.Select(m => new LeagueTeamMemberDto(
                    m.UserId,
                    m.DisplayName,
                    (LeagueTeamRole)m.Role,
                    ToUtcOffset(m.JoinedAtUtc))).ToList());

        return teamRows.Select(t =>
        {
            List<LeagueTeamMemberDto> members = membersByTeam.GetValueOrDefault(t.TeamId, []);
            bool canSeeCode = viewerIsAdmin ||
                              (viewerUserId.HasValue && (t.CaptainUserId == viewerUserId.Value || members.Any(m => m.UserId == viewerUserId.Value)));
            return MapTeam(t, members, includeJoinCode: canSeeCode);
        }).ToArray();
    }

    public async Task<LeagueTeamDto> CreateTeamAsync(
        Guid leagueId,
        string name,
        Guid? captainUserId,
        string joinCode,
        bool isSoloEntity = false,
        CancellationToken cancellationToken = default)
    {
        const string insertTeamSql = """
            INSERT INTO league_teams (league_id, name, captain_user_id, join_code, is_archived, is_solo_entity)
            VALUES (@LeagueId, @Name, @CaptainUserId, @JoinCode, false, @IsSoloEntity)
            RETURNING
                team_id AS TeamId,
                league_id AS LeagueId,
                name AS Name,
                captain_user_id AS CaptainUserId,
                join_code AS JoinCode,
                is_archived AS IsArchived,
                is_solo_entity AS IsSoloEntity,
                created_at_utc AS CreatedAtUtc;
            """;

        const string insertCaptainSql = """
            INSERT INTO league_team_members (team_id, league_id, user_id, role)
            VALUES (@TeamId, @LeagueId, @UserId, 0)
            ON CONFLICT (team_id, user_id) DO NOTHING;
            """;

        const string removeFromOtherTeamsSql = """
            DELETE FROM league_team_members
            WHERE league_id = @LeagueId
              AND user_id = @UserId
              AND team_id <> @TeamId;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(cancellationToken);

        TeamRow row = await conn.QuerySingleAsync<TeamRow>(
            new CommandDefinition(
                insertTeamSql,
                new { LeagueId = leagueId, Name = name, CaptainUserId = captainUserId, JoinCode = joinCode, IsSoloEntity = isSoloEntity },
                tx,
                cancellationToken: cancellationToken));

        List<LeagueTeamMemberDto> members = [];
        if (captainUserId.HasValue)
        {
            await conn.ExecuteAsync(
                new CommandDefinition(
                    removeFromOtherTeamsSql,
                    new { LeagueId = leagueId, UserId = captainUserId.Value, row.TeamId },
                    tx,
                    cancellationToken: cancellationToken));

            await conn.ExecuteAsync(
                new CommandDefinition(
                    insertCaptainSql,
                    new { row.TeamId, LeagueId = leagueId, UserId = captainUserId.Value },
                    tx,
                    cancellationToken: cancellationToken));

            string? captainName = await conn.ExecuteScalarAsync<string?>(
                new CommandDefinition("SELECT display_name FROM users WHERE user_id = @UserId;", new { UserId = captainUserId.Value }, tx, cancellationToken: cancellationToken));
            members.Add(new LeagueTeamMemberDto(captainUserId.Value, captainName ?? "Captain", LeagueTeamRole.Captain, DateTimeOffset.UtcNow));
        }

        await tx.CommitAsync(cancellationToken);
        return MapTeam(row, members, includeJoinCode: true);
    }

    public async Task<TeamJoinResult> JoinTeamByCodeAsync(
        Guid leagueId,
        string joinCode,
        Guid userId,
        int maxTeamSize,
        RosterTransferPolicy transferPolicy,
        CancellationToken cancellationToken = default)
    {
        const string findTeamSql = """
            SELECT
                team_id AS TeamId,
                league_id AS LeagueId,
                name AS Name,
                captain_user_id AS CaptainUserId,
                join_code AS JoinCode,
                is_archived AS IsArchived,
                is_solo_entity AS IsSoloEntity,
                created_at_utc AS CreatedAtUtc
            FROM league_teams
            WHERE league_id = @LeagueId
              AND upper(join_code) = upper(@JoinCode)
              AND is_archived = false
            LIMIT 1
            FOR UPDATE;
            """;

        const string currentMemberTeamsSql = """
            SELECT team_id
            FROM league_team_members
            WHERE league_id = @LeagueId AND user_id = @UserId;
            """;

        const string countMembersSql = """
            SELECT COUNT(*)::int
            FROM league_team_members
            WHERE team_id = @TeamId;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(cancellationToken);

        TeamRow? team = await conn.QuerySingleOrDefaultAsync<TeamRow>(
            new CommandDefinition(findTeamSql, new { LeagueId = leagueId, JoinCode = joinCode.Trim() }, tx, cancellationToken: cancellationToken));

        if (team is null)
        {
            return new TeamJoinResult(TeamJoinStatus.TeamNotFound);
        }

        List<Guid> existingTeamIds = (await conn.QueryAsync<Guid>(
            new CommandDefinition(currentMemberTeamsSql, new { LeagueId = leagueId, UserId = userId }, tx, cancellationToken: cancellationToken))).ToList();

        if (existingTeamIds.Contains(team.TeamId))
        {
            return new TeamJoinResult(TeamJoinStatus.AlreadyOnTeam);
        }

        if (existingTeamIds.Count > 0 && transferPolicy == RosterTransferPolicy.AdminApprovalRequired)
        {
            return new TeamJoinResult(TeamJoinStatus.TransferRequiresApproval);
        }

        int memberCount = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(countMembersSql, new { team.TeamId }, tx, cancellationToken: cancellationToken));
        if (memberCount >= maxTeamSize)
        {
            return new TeamJoinResult(TeamJoinStatus.TeamFull);
        }

        if (existingTeamIds.Count > 0)
        {
            await conn.ExecuteAsync(
                new CommandDefinition(
                    "DELETE FROM league_team_members WHERE league_id = @LeagueId AND user_id = @UserId;",
                    new { LeagueId = leagueId, UserId = userId },
                    tx,
                    cancellationToken: cancellationToken));
        }

        await conn.ExecuteAsync(
            new CommandDefinition(
                "INSERT INTO league_team_members (team_id, league_id, user_id, role) VALUES (@TeamId, @LeagueId, @UserId, 1);",
                new { team.TeamId, LeagueId = leagueId, UserId = userId },
                tx,
                cancellationToken: cancellationToken));

        List<TeamMemberRow> members = (await conn.QueryAsync<TeamMemberRow>(
            new CommandDefinition(
                """
                SELECT tm.team_id AS TeamId, tm.user_id AS UserId, u.display_name AS DisplayName, tm.role AS Role, tm.joined_at_utc AS JoinedAtUtc
                FROM league_team_members tm
                INNER JOIN users u ON u.user_id = tm.user_id
                WHERE tm.team_id = @TeamId
                ORDER BY tm.role ASC, u.display_name ASC;
                """,
                new { team.TeamId },
                tx,
                cancellationToken: cancellationToken))).ToList();

        await tx.CommitAsync(cancellationToken);
        return new TeamJoinResult(
            TeamJoinStatus.Joined,
            MapTeam(team, members.Select(m => new LeagueTeamMemberDto(m.UserId, m.DisplayName, (LeagueTeamRole)m.Role, ToUtcOffset(m.JoinedAtUtc))).ToArray(), includeJoinCode: true));
    }

    public async Task<TeamJoinStatus> AddMemberAsync(
        Guid leagueId,
        Guid teamId,
        Guid userId,
        LeagueTeamRole role,
        int maxTeamSize,
        CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(cancellationToken);

        TeamRow? team = await conn.QuerySingleOrDefaultAsync<TeamRow>(
            new CommandDefinition(
                """
                SELECT team_id AS TeamId, league_id AS LeagueId, name AS Name, captain_user_id AS CaptainUserId,
                       join_code AS JoinCode, is_archived AS IsArchived, is_solo_entity AS IsSoloEntity, created_at_utc AS CreatedAtUtc
                FROM league_teams
                WHERE league_id = @LeagueId AND team_id = @TeamId
                FOR UPDATE;
                """,
                new { LeagueId = leagueId, TeamId = teamId },
                tx,
                cancellationToken: cancellationToken));

        if (team is null)
        {
            return TeamJoinStatus.TeamNotFound;
        }

        if (team.IsArchived)
        {
            return TeamJoinStatus.TeamArchived;
        }

        int exists = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT COUNT(*)::int FROM league_team_members WHERE team_id = @TeamId AND user_id = @UserId;",
                new { TeamId = teamId, UserId = userId },
                tx,
                cancellationToken: cancellationToken));
        if (exists > 0)
        {
            return TeamJoinStatus.AlreadyOnTeam;
        }

        int memberCount = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition("SELECT COUNT(*)::int FROM league_team_members WHERE team_id = @TeamId;", new { TeamId = teamId }, tx, cancellationToken: cancellationToken));
        if (memberCount >= maxTeamSize)
        {
            return TeamJoinStatus.TeamFull;
        }

        await conn.ExecuteAsync(
            new CommandDefinition(
                "DELETE FROM league_team_members WHERE league_id = @LeagueId AND user_id = @UserId;",
                new { LeagueId = leagueId, UserId = userId },
                tx,
                cancellationToken: cancellationToken));

        await conn.ExecuteAsync(
            new CommandDefinition(
                "INSERT INTO league_team_members (team_id, league_id, user_id, role) VALUES (@TeamId, @LeagueId, @UserId, @Role);",
                new { TeamId = teamId, LeagueId = leagueId, UserId = userId, Role = (int)role },
                tx,
                cancellationToken: cancellationToken));

        if (role == LeagueTeamRole.Captain)
        {
            await conn.ExecuteAsync(
                new CommandDefinition(
                    "UPDATE league_teams SET captain_user_id = @UserId WHERE team_id = @TeamId;",
                    new { UserId = userId, TeamId = teamId },
                    tx,
                    cancellationToken: cancellationToken));
        }

        await tx.CommitAsync(cancellationToken);
        return TeamJoinStatus.Joined;
    }

    public async Task<TeamLeaveResult> LeaveTeamAsync(
        Guid leagueId,
        Guid teamId,
        Guid userId,
        bool confirmArchive,
        CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(cancellationToken);

        Guid? exists = await conn.ExecuteScalarAsync<Guid?>(
            new CommandDefinition(
                "SELECT team_id FROM league_teams WHERE league_id = @LeagueId AND team_id = @TeamId FOR UPDATE;",
                new { LeagueId = leagueId, TeamId = teamId },
                tx,
                cancellationToken: cancellationToken));

        if (!exists.HasValue)
        {
            return new TeamLeaveResult(TeamLeaveStatus.TeamNotFound);
        }

        int isMember = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT COUNT(*)::int FROM league_team_members WHERE team_id = @TeamId AND user_id = @UserId;",
                new { TeamId = teamId, UserId = userId },
                tx,
                cancellationToken: cancellationToken));
        if (isMember == 0)
        {
            return new TeamLeaveResult(TeamLeaveStatus.NotAMember);
        }

        int memberCount = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT COUNT(*)::int FROM league_team_members WHERE team_id = @TeamId;",
                new { TeamId = teamId },
                tx,
                cancellationToken: cancellationToken));

        bool isLastMember = memberCount <= 1;
        if (isLastMember && !confirmArchive)
        {
            return new TeamLeaveResult(TeamLeaveStatus.ArchiveConfirmationRequired);
        }

        await conn.ExecuteAsync(
            new CommandDefinition(
                "DELETE FROM league_team_members WHERE team_id = @TeamId AND user_id = @UserId;",
                new { TeamId = teamId, UserId = userId },
                tx,
                cancellationToken: cancellationToken));

        bool archived = false;
        if (isLastMember)
        {
            await conn.ExecuteAsync(
                new CommandDefinition(
                    "UPDATE league_teams SET is_archived = true, captain_user_id = NULL WHERE team_id = @TeamId;",
                    new { TeamId = teamId },
                    tx,
                    cancellationToken: cancellationToken));
            archived = true;
        }
        else
        {
            await conn.ExecuteAsync(
                new CommandDefinition(
                    """
                    UPDATE league_teams
                    SET captain_user_id = (
                        SELECT user_id FROM league_team_members
                        WHERE team_id = @TeamId
                        ORDER BY role ASC, joined_at_utc ASC
                        LIMIT 1
                    )
                    WHERE team_id = @TeamId AND captain_user_id = @UserId;
                    """,
                    new { TeamId = teamId, UserId = userId },
                    tx,
                    cancellationToken: cancellationToken));
        }

        await tx.CommitAsync(cancellationToken);
        return new TeamLeaveResult(TeamLeaveStatus.Left, archived);
    }

    public async Task<bool> SetTeamArchivedAsync(
        Guid leagueId,
        Guid teamId,
        bool isArchived,
        CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        int affected = await conn.ExecuteAsync(
            new CommandDefinition(
                "UPDATE league_teams SET is_archived = @IsArchived WHERE league_id = @LeagueId AND team_id = @TeamId;",
                new { LeagueId = leagueId, TeamId = teamId, IsArchived = isArchived },
                cancellationToken: cancellationToken));
        return affected > 0;
    }

    public async Task<bool> TransferCaptainAsync(
        Guid leagueId,
        Guid teamId,
        Guid newCaptainUserId,
        CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(cancellationToken);

        int isMember = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT COUNT(*)::int FROM league_team_members WHERE league_id = @LeagueId AND team_id = @TeamId AND user_id = @UserId;",
                new { LeagueId = leagueId, TeamId = teamId, UserId = newCaptainUserId },
                tx,
                cancellationToken: cancellationToken));
        if (isMember == 0)
        {
            return false;
        }

        await conn.ExecuteAsync(
            new CommandDefinition(
                "UPDATE league_team_members SET role = 1 WHERE team_id = @TeamId AND role = 0;",
                new { TeamId = teamId },
                tx,
                cancellationToken: cancellationToken));
        await conn.ExecuteAsync(
            new CommandDefinition(
                "UPDATE league_team_members SET role = 0 WHERE team_id = @TeamId AND user_id = @UserId;",
                new { TeamId = teamId, UserId = newCaptainUserId },
                tx,
                cancellationToken: cancellationToken));
        await conn.ExecuteAsync(
            new CommandDefinition(
                "UPDATE league_teams SET captain_user_id = @UserId WHERE team_id = @TeamId;",
                new { TeamId = teamId, UserId = newCaptainUserId },
                tx,
                cancellationToken: cancellationToken));

        await tx.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<LeagueTeamDto?> GetActiveTeamForUserAsync(
        Guid leagueId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<LeagueTeamDto> teams = await ListTeamsAsync(leagueId, userId, viewerIsAdmin: false, cancellationToken);
        return teams.FirstOrDefault(t => t.Members.Any(m => m.UserId == userId));
    }

    private static LeagueTeamDto MapTeam(TeamRow t, IReadOnlyList<LeagueTeamMemberDto> members, bool includeJoinCode) =>
        new(
            t.TeamId,
            t.LeagueId,
            t.Name,
            t.CaptainUserId,
            includeJoinCode ? t.JoinCode : null,
            t.IsArchived,
            t.IsSoloEntity,
            ToUtcOffset(t.CreatedAtUtc),
            members);

    private static DateTimeOffset ToUtcOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private sealed class TeamRow
    {
        public Guid TeamId { get; set; }
        public Guid LeagueId { get; set; }
        public string Name { get; set; } = string.Empty;
        public Guid? CaptainUserId { get; set; }
        public string JoinCode { get; set; } = string.Empty;
        public bool IsArchived { get; set; }
        public bool IsSoloEntity { get; set; }
        public DateTime CreatedAtUtc { get; set; }
    }

    private sealed class TeamMemberRow
    {
        public Guid TeamId { get; set; }
        public Guid UserId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public int Role { get; set; }
        public DateTime JoinedAtUtc { get; set; }
    }
}
