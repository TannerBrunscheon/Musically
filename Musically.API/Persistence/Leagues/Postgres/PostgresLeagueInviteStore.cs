using Dapper;
using Musically.API.Contracts;
using Npgsql;

namespace Musically.API.Persistence.Leagues.Postgres;

public sealed class PostgresLeagueInviteStore(NpgsqlDataSource dataSource) : ILeagueInviteStore
{
    public async Task<LeagueHostInviteDto> CreateInviteAsync(
        Guid leagueId,
        string tokenHash,
        string? email,
        Guid createdByUserId,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO league_host_invites (league_id, token_hash, email, role, created_by_user_id, expires_at_utc)
            VALUES (@LeagueId, @TokenHash, @Email, 1, @CreatedByUserId, @ExpiresAtUtc)
            RETURNING
                invite_id AS InviteId,
                league_id AS LeagueId,
                email AS Email,
                role AS Role,
                created_at_utc AS CreatedAtUtc,
                expires_at_utc AS ExpiresAtUtc,
                accepted_at_utc AS AcceptedAtUtc,
                revoked_at_utc AS RevokedAtUtc;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        InviteRow row = await conn.QuerySingleAsync<InviteRow>(
            new CommandDefinition(
                sql,
                new { LeagueId = leagueId, TokenHash = tokenHash, Email = email, CreatedByUserId = createdByUserId, ExpiresAtUtc = expiresAtUtc },
                cancellationToken: cancellationToken));

        return Map(row);
    }

    public async Task<IReadOnlyList<LeagueHostInviteDto>> ListInvitesAsync(
        Guid leagueId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                invite_id AS InviteId,
                league_id AS LeagueId,
                email AS Email,
                role AS Role,
                created_at_utc AS CreatedAtUtc,
                expires_at_utc AS ExpiresAtUtc,
                accepted_at_utc AS AcceptedAtUtc,
                revoked_at_utc AS RevokedAtUtc
            FROM league_host_invites
            WHERE league_id = @LeagueId
            ORDER BY created_at_utc DESC;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        IEnumerable<InviteRow> rows = await conn.QueryAsync<InviteRow>(
            new CommandDefinition(sql, new { LeagueId = leagueId }, cancellationToken: cancellationToken));

        return rows.Select(Map).ToArray();
    }

    public async Task<bool> RevokeInviteAsync(
        Guid leagueId,
        Guid inviteId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE league_host_invites
            SET revoked_at_utc = now()
            WHERE league_id = @LeagueId
              AND invite_id = @InviteId
              AND accepted_at_utc IS NULL
              AND revoked_at_utc IS NULL;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        int affected = await conn.ExecuteAsync(
            new CommandDefinition(sql, new { LeagueId = leagueId, InviteId = inviteId }, cancellationToken: cancellationToken));
        return affected > 0;
    }

    public async Task<InviteAcceptResult> AcceptInviteAsync(
        string tokenHash,
        Guid acceptingUserId,
        CancellationToken cancellationToken = default)
    {
        const string selectSql = """
            SELECT
                i.invite_id AS InviteId,
                i.league_id AS LeagueId,
                l.slug AS LeagueSlug,
                i.role AS Role,
                i.expires_at_utc AS ExpiresAtUtc,
                i.accepted_at_utc AS AcceptedAtUtc,
                i.revoked_at_utc AS RevokedAtUtc
            FROM league_host_invites i
            INNER JOIN leagues l ON l.league_id = i.league_id
            WHERE i.token_hash = @TokenHash
            FOR UPDATE OF i;
            """;

        const string markAcceptedSql = """
            UPDATE league_host_invites
            SET accepted_by_user_id = @UserId,
                accepted_at_utc = now()
            WHERE invite_id = @InviteId;
            """;

        const string insertMemberSql = """
            INSERT INTO league_members (league_id, user_id, role)
            VALUES (@LeagueId, @UserId, @Role)
            ON CONFLICT (league_id, user_id) DO NOTHING;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(cancellationToken);

        AcceptRow? row = await conn.QuerySingleOrDefaultAsync<AcceptRow>(
            new CommandDefinition(selectSql, new { TokenHash = tokenHash }, tx, cancellationToken: cancellationToken));

        if (row is null)
        {
            return new InviteAcceptResult(InviteAcceptStatus.NotFound);
        }

        if (row.RevokedAtUtc.HasValue)
        {
            return new InviteAcceptResult(InviteAcceptStatus.Revoked);
        }

        if (row.AcceptedAtUtc.HasValue)
        {
            return new InviteAcceptResult(InviteAcceptStatus.AlreadyUsed);
        }

        if (ToUtcOffset(row.ExpiresAtUtc) <= DateTimeOffset.UtcNow)
        {
            return new InviteAcceptResult(InviteAcceptStatus.Expired);
        }

        await conn.ExecuteAsync(
            new CommandDefinition(markAcceptedSql, new { row.InviteId, UserId = acceptingUserId }, tx, cancellationToken: cancellationToken));

        await conn.ExecuteAsync(
            new CommandDefinition(insertMemberSql, new { row.LeagueId, UserId = acceptingUserId, row.Role }, tx, cancellationToken: cancellationToken));

        await tx.CommitAsync(cancellationToken);
        return new InviteAcceptResult(InviteAcceptStatus.Accepted, row.LeagueSlug, row.LeagueId);
    }

    private static LeagueHostInviteDto Map(InviteRow r) =>
        new(
            r.InviteId,
            r.LeagueId,
            r.Email,
            (LeagueMemberRole)r.Role,
            ToUtcOffset(r.CreatedAtUtc),
            ToUtcOffset(r.ExpiresAtUtc),
            r.AcceptedAtUtc.HasValue ? ToUtcOffset(r.AcceptedAtUtc.Value) : null,
            r.RevokedAtUtc.HasValue ? ToUtcOffset(r.RevokedAtUtc.Value) : null);

    private static DateTimeOffset ToUtcOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private sealed class InviteRow
    {
        public Guid InviteId { get; set; }
        public Guid LeagueId { get; set; }
        public string? Email { get; set; }
        public int Role { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime ExpiresAtUtc { get; set; }
        public DateTime? AcceptedAtUtc { get; set; }
        public DateTime? RevokedAtUtc { get; set; }
    }

    private sealed class AcceptRow
    {
        public Guid InviteId { get; set; }
        public Guid LeagueId { get; set; }
        public string LeagueSlug { get; set; } = string.Empty;
        public int Role { get; set; }
        public DateTime ExpiresAtUtc { get; set; }
        public DateTime? AcceptedAtUtc { get; set; }
        public DateTime? RevokedAtUtc { get; set; }
    }
}
