using System.Text.Json;
using System.Text.Json.Serialization;
using Dapper;
using Musically.API.Contracts;
using Musically.API.Game;
using Npgsql;

namespace Musically.API.Persistence.Leagues.Postgres;

public sealed class PostgresLeagueStore(NpgsqlDataSource dataSource) : ILeagueStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<IReadOnlyList<LeagueSummaryDto>> ListForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                l.league_id AS LeagueId,
                l.owner_user_id AS OwnerUserId,
                l.name AS Name,
                l.slug AS Slug,
                lm.role AS CurrentUserRole,
                l.league_settings_json::text AS SettingsJson,
                l.created_at_utc AS CreatedAtUtc,
                l.updated_at_utc AS UpdatedAtUtc
            FROM leagues l
            INNER JOIN league_members lm ON lm.league_id = l.league_id AND lm.user_id = @UserId
            ORDER BY l.updated_at_utc DESC, l.name ASC;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        IEnumerable<LeagueSummaryRow> rows = await conn.QueryAsync<LeagueSummaryRow>(
            new CommandDefinition(sql, new { UserId = userId }, cancellationToken: cancellationToken));

        return rows.Select(r => new LeagueSummaryDto(
            r.LeagueId,
            r.OwnerUserId,
            r.Name,
            r.Slug,
            r.CurrentUserRole.HasValue ? (LeagueMemberRole)r.CurrentUserRole.Value : null,
            DeserializeSettings(r.SettingsJson),
            ToUtcOffset(r.CreatedAtUtc),
            ToUtcOffset(r.UpdatedAtUtc))).ToArray();
    }

    public async Task<LeagueDetailDto?> GetBySlugAsync(
        string slug,
        Guid? viewerUserId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                l.league_id AS LeagueId,
                l.owner_user_id AS OwnerUserId,
                l.name AS Name,
                l.slug AS Slug,
                lm.role AS CurrentUserRole,
                l.league_settings_json::text AS SettingsJson,
                l.default_rules_json::text AS RulesJson,
                l.created_at_utc AS CreatedAtUtc,
                l.updated_at_utc AS UpdatedAtUtc
            FROM leagues l
            LEFT JOIN league_members lm
                ON lm.league_id = l.league_id AND lm.user_id = @ViewerUserId
            WHERE lower(l.slug) = lower(@Slug)
            LIMIT 1;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        LeagueDetailRow? row = await conn.QuerySingleOrDefaultAsync<LeagueDetailRow>(
            new CommandDefinition(sql, new { Slug = slug, ViewerUserId = viewerUserId }, cancellationToken: cancellationToken));

        return row is null ? null : MapDetail(row);
    }

    public async Task<LeagueDetailDto> CreateLeagueAsync(
        Guid ownerUserId,
        string name,
        string slug,
        LeagueSettingsDto settings,
        RoomOptionsDto defaultRules,
        CancellationToken cancellationToken = default)
    {
        const string insertLeagueSql = """
            INSERT INTO leagues (owner_user_id, name, slug, league_settings_json, default_rules_json)
            VALUES (@OwnerUserId, @Name, @Slug, @SettingsJson::jsonb, @RulesJson::jsonb)
            RETURNING
                league_id AS LeagueId,
                owner_user_id AS OwnerUserId,
                name AS Name,
                slug AS Slug,
                0 AS CurrentUserRole,
                league_settings_json::text AS SettingsJson,
                default_rules_json::text AS RulesJson,
                created_at_utc AS CreatedAtUtc,
                updated_at_utc AS UpdatedAtUtc;
            """;

        const string insertMemberSql = """
            INSERT INTO league_members (league_id, user_id, role)
            VALUES (@LeagueId, @UserId, 0)
            ON CONFLICT (league_id, user_id) DO NOTHING;
            """;

        string settingsJson = JsonSerializer.Serialize(settings, JsonOptions);
        string rulesJson = JsonSerializer.Serialize(RoomOptionsNormalizer.NormalizeOptions(defaultRules), JsonOptions);

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(cancellationToken);

        LeagueDetailRow row = await conn.QuerySingleAsync<LeagueDetailRow>(
            new CommandDefinition(
                insertLeagueSql,
                new { OwnerUserId = ownerUserId, Name = name, Slug = slug, SettingsJson = settingsJson, RulesJson = rulesJson },
                tx,
                cancellationToken: cancellationToken));

        await conn.ExecuteAsync(
            new CommandDefinition(
                insertMemberSql,
                new { row.LeagueId, UserId = ownerUserId },
                tx,
                cancellationToken: cancellationToken));

        await tx.CommitAsync(cancellationToken);
        return MapDetail(row);
    }

    public async Task<LeagueDetailDto?> UpdateSettingsAsync(
        Guid leagueId,
        string? name,
        LeagueSettingsDto settings,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE leagues l
            SET
                name = COALESCE(NULLIF(@Name, ''), l.name),
                league_settings_json = @SettingsJson::jsonb,
                updated_at_utc = now()
            WHERE l.league_id = @LeagueId
            RETURNING
                l.league_id AS LeagueId,
                l.owner_user_id AS OwnerUserId,
                l.name AS Name,
                l.slug AS Slug,
                (SELECT lm.role FROM league_members lm WHERE lm.league_id = l.league_id AND lm.user_id = @ActorUserId) AS CurrentUserRole,
                l.league_settings_json::text AS SettingsJson,
                l.default_rules_json::text AS RulesJson,
                l.created_at_utc AS CreatedAtUtc,
                l.updated_at_utc AS UpdatedAtUtc;
            """;

        string settingsJson = JsonSerializer.Serialize(settings, JsonOptions);
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        LeagueDetailRow? row = await conn.QuerySingleOrDefaultAsync<LeagueDetailRow>(
            new CommandDefinition(
                sql,
                new { LeagueId = leagueId, Name = name?.Trim() ?? string.Empty, SettingsJson = settingsJson, ActorUserId = actorUserId },
                cancellationToken: cancellationToken));

        return row is null ? null : MapDetail(row);
    }

    public async Task<LeagueDetailDto?> UpdateDefaultRulesAsync(
        Guid leagueId,
        RoomOptionsDto defaultRules,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE leagues l
            SET
                default_rules_json = @RulesJson::jsonb,
                updated_at_utc = now()
            WHERE l.league_id = @LeagueId
            RETURNING
                l.league_id AS LeagueId,
                l.owner_user_id AS OwnerUserId,
                l.name AS Name,
                l.slug AS Slug,
                (SELECT lm.role FROM league_members lm WHERE lm.league_id = l.league_id AND lm.user_id = @ActorUserId) AS CurrentUserRole,
                l.league_settings_json::text AS SettingsJson,
                l.default_rules_json::text AS RulesJson,
                l.created_at_utc AS CreatedAtUtc,
                l.updated_at_utc AS UpdatedAtUtc;
            """;

        string rulesJson = JsonSerializer.Serialize(RoomOptionsNormalizer.NormalizeOptions(defaultRules), JsonOptions);
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        LeagueDetailRow? row = await conn.QuerySingleOrDefaultAsync<LeagueDetailRow>(
            new CommandDefinition(
                sql,
                new { LeagueId = leagueId, RulesJson = rulesJson, ActorUserId = actorUserId },
                cancellationToken: cancellationToken));

        return row is null ? null : MapDetail(row);
    }

    public async Task<LeagueMemberRole?> GetMemberRoleAsync(
        Guid leagueId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT role
            FROM league_members
            WHERE league_id = @LeagueId AND user_id = @UserId
            LIMIT 1;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        int? role = await conn.ExecuteScalarAsync<int?>(
            new CommandDefinition(sql, new { LeagueId = leagueId, UserId = userId }, cancellationToken: cancellationToken));

        return role.HasValue ? (LeagueMemberRole)role.Value : null;
    }

    public async Task<IReadOnlyList<LeagueMemberDto>> ListMembersAsync(
        Guid leagueId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                lm.user_id AS UserId,
                u.display_name AS DisplayName,
                lm.role AS Role,
                lm.joined_at_utc AS JoinedAtUtc
            FROM league_members lm
            INNER JOIN users u ON u.user_id = lm.user_id
            WHERE lm.league_id = @LeagueId
            ORDER BY lm.role ASC, u.display_name ASC;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        IEnumerable<LeagueMemberRow> rows = await conn.QueryAsync<LeagueMemberRow>(
            new CommandDefinition(sql, new { LeagueId = leagueId }, cancellationToken: cancellationToken));

        return rows.Select(r => new LeagueMemberDto(
            r.UserId,
            r.DisplayName,
            (LeagueMemberRole)r.Role,
            ToUtcOffset(r.JoinedAtUtc))).ToArray();
    }

    public async Task<LeagueHostLookupDto?> LookupUserExactAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                user_id AS UserId,
                display_name AS DisplayName
            FROM users
            WHERE lower(display_name) = lower(@Query)
               OR (email IS NOT NULL AND lower(email) = lower(@Query))
            LIMIT 1;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        return await conn.QuerySingleOrDefaultAsync<LeagueHostLookupDto>(
            new CommandDefinition(sql, new { Query = query.Trim() }, cancellationToken: cancellationToken));
    }

    public async Task<bool> ConnectHostMemberAsync(
        Guid leagueId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO league_members (league_id, user_id, role)
            VALUES (@LeagueId, @UserId, 1)
            ON CONFLICT (league_id, user_id) DO NOTHING;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        int affected = await conn.ExecuteAsync(
            new CommandDefinition(sql, new { LeagueId = leagueId, UserId = userId }, cancellationToken: cancellationToken));
        return affected > 0;
    }

    public async Task<bool> RemoveHostMemberAsync(
        Guid leagueId,
        Guid targetUserId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            DELETE FROM league_members lm
            USING leagues l
            WHERE lm.league_id = l.league_id
              AND lm.league_id = @LeagueId
              AND lm.user_id = @TargetUserId
              AND l.owner_user_id <> @TargetUserId;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        int affected = await conn.ExecuteAsync(
            new CommandDefinition(sql, new { LeagueId = leagueId, TargetUserId = targetUserId }, cancellationToken: cancellationToken));
        return affected > 0;
    }

    private static LeagueDetailDto MapDetail(LeagueDetailRow r) =>
        new(
            r.LeagueId,
            r.OwnerUserId,
            r.Name,
            r.Slug,
            r.CurrentUserRole.HasValue ? (LeagueMemberRole)r.CurrentUserRole.Value : null,
            DeserializeSettings(r.SettingsJson),
            DeserializeRules(r.RulesJson),
            ToUtcOffset(r.CreatedAtUtc),
            ToUtcOffset(r.UpdatedAtUtc));

    private static DateTimeOffset ToUtcOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private static LeagueSettingsDto DeserializeSettings(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return LeagueSettingsDto.Default;
        }

        return JsonSerializer.Deserialize<LeagueSettingsDto>(json, JsonOptions) ?? LeagueSettingsDto.Default;
    }

    private static RoomOptionsDto DeserializeRules(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new RoomOptionsDto();
        }

        RoomOptionsDto? parsed = JsonSerializer.Deserialize<RoomOptionsDto>(json, JsonOptions);
        return RoomOptionsNormalizer.NormalizeOptions(parsed ?? new RoomOptionsDto());
    }

    private sealed class LeagueSummaryRow
    {
        public Guid LeagueId { get; set; }
        public Guid OwnerUserId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Slug { get; set; } = string.Empty;
        public int? CurrentUserRole { get; set; }
        public string? SettingsJson { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }

    private sealed class LeagueDetailRow
    {
        public Guid LeagueId { get; set; }
        public Guid OwnerUserId { get; set; }
        public string Name { get; set; } = string.Empty;
        public string Slug { get; set; } = string.Empty;
        public int? CurrentUserRole { get; set; }
        public string? SettingsJson { get; set; }
        public string? RulesJson { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }

    private sealed class LeagueMemberRow
    {
        public Guid UserId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public int Role { get; set; }
        public DateTime JoinedAtUtc { get; set; }
    }
}
