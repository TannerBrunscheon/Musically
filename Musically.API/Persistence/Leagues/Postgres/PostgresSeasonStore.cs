using System.Text.Json;
using System.Text.Json.Serialization;
using Dapper;
using Musically.API.Contracts;
using Musically.API.Game.Leagues;
using Npgsql;

namespace Musically.API.Persistence.Leagues.Postgres;

public sealed class PostgresSeasonStore(NpgsqlDataSource dataSource) : ISeasonStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<SeasonRulesDto> GetDefaultSeasonRulesAsync(
        Guid leagueId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT default_season_rules_json::text
            FROM leagues
            WHERE league_id = @LeagueId;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        string? json = await conn.ExecuteScalarAsync<string?>(
            new CommandDefinition(sql, new { LeagueId = leagueId }, cancellationToken: cancellationToken));

        return DeserializeRules(json);
    }

    public async Task<SeasonRulesDto> UpdateDefaultSeasonRulesAsync(
        Guid leagueId,
        SeasonRulesDto rules,
        CancellationToken cancellationToken = default)
    {
        SeasonRulesDto normalized = SeasonRulesNormalizer.Normalize(rules);
        string json = JsonSerializer.Serialize(normalized, JsonOptions);

        const string sql = """
            UPDATE leagues
            SET default_season_rules_json = @Json::jsonb,
                updated_at_utc = now()
            WHERE league_id = @LeagueId;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await conn.ExecuteAsync(
            new CommandDefinition(sql, new { LeagueId = leagueId, Json = json }, cancellationToken: cancellationToken));

        return normalized;
    }

    public async Task<IReadOnlyList<SeasonSummaryDto>> ListSeasonsAsync(
        Guid leagueId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                s.season_id AS SeasonId,
                s.league_id AS LeagueId,
                s.season_number AS SeasonNumber,
                s.name AS Name,
                s.status AS Status,
                s.rules_json::text AS RulesJson,
                s.rules_locked_at_utc AS RulesLockedAtUtc,
                s.starts_at_utc AS StartsAtUtc,
                s.ends_at_utc AS EndsAtUtc,
                s.target_weeks AS TargetWeeks,
                s.created_at_utc AS CreatedAtUtc,
                s.activated_at_utc AS ActivatedAtUtc,
                s.archived_at_utc AS ArchivedAtUtc,
                COALESCE((
                    SELECT COUNT(DISTINCT m.room_code)::int
                    FROM league_match_results m
                    WHERE m.season_id = s.season_id
                      AND m.counts_toward_standings = true
                      AND m.is_voided = false
                ), 0) AS CountedMatches,
                COALESCE((
                    SELECT COUNT(*)::int
                    FROM season_rosters sr
                    WHERE sr.season_id = s.season_id
                      AND sr.status = 0
                ), 0) AS RosterCount
            FROM seasons s
            WHERE s.league_id = @LeagueId
            ORDER BY s.season_number DESC;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        SeasonRow[] rows = (await conn.QueryAsync<SeasonRow>(
            new CommandDefinition(sql, new { LeagueId = leagueId }, cancellationToken: cancellationToken))).ToArray();

        if (rows.Length == 0)
        {
            return [];
        }

        Dictionary<Guid, List<SeasonChampionDto>> championsBySeason = await LoadChampionsBySeasonAsync(conn, leagueId, cancellationToken);
        return rows.Select(r => MapSummary(r, championsBySeason.GetValueOrDefault(r.SeasonId) ?? [])).ToArray();
    }

    public async Task<SeasonSummaryDto?> GetOpenSeasonAsync(
        Guid leagueId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<SeasonSummaryDto> seasons = await ListSeasonsAsync(leagueId, cancellationToken);
        return seasons.FirstOrDefault(s => s.Status != SeasonStatus.Archived);
    }

    public async Task<SeasonDetailDto?> GetSeasonDetailAsync(
        LeagueDetailDto league,
        Guid seasonId,
        CancellationToken cancellationToken = default)
    {
        IReadOnlyList<SeasonSummaryDto> all = await ListSeasonsAsync(league.LeagueId, cancellationToken);
        SeasonSummaryDto? summary = all.FirstOrDefault(s => s.SeasonId == seasonId);
        if (summary is null)
        {
            return null;
        }

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        SeasonRosterEntryDto[] roster = await LoadRosterAsync(conn, seasonId, cancellationToken);
        LeagueMatchResultFact[] seasonFacts = await LoadSeasonMatchFactsAsync(conn, league.LeagueId, seasonId, cancellationToken);
        LeagueMatchResultFact[] allLeagueFacts = await LoadAllLeagueMatchFactsAsync(conn, league.LeagueId, cancellationToken);

        LeagueRecentMatchDto[] matches = seasonFacts
            .GroupBy(f => f.RoomCode, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                LeagueMatchResultFact winner = g.OrderBy(f => f.FinalRank).ThenByDescending(f => f.FinalPoints).First();
                return new LeagueRecentMatchDto(
                    g.Key,
                    g.Any(f => f.CountsTowardStandings),
                    winner.CompetitionFormat,
                    g.Count(),
                    winner.EntityName,
                    winner.FinalPoints,
                    g.Max(f => f.PlayedAtUtc),
                    seasonId,
                    g.Any(f => f.IsVoided),
                    g.FirstOrDefault(f => f.IsVoided)?.VoidReason,
                    g.Where(f => f.VoidedAtUtc.HasValue).Select(f => f.VoidedAtUtc).Max());
            })
            .OrderByDescending(m => m.PlayedAtUtc)
            .ToArray();

        Dictionary<Guid, IReadOnlyList<SeasonMemberInfo>> membersByTeam = roster
            .Where(r => r.EntityType == LeagueEntityType.Team && r.Status == SeasonRosterStatus.Active)
            .ToDictionary(
                r => r.EntityId,
                r => (IReadOnlyList<SeasonMemberInfo>)r.Members
                    .Select(m => new SeasonMemberInfo(m.UserId, m.DisplayName, m.Role))
                    .ToArray());

        (IReadOnlyList<string> windowRooms, Dictionary<Guid, int> userCounts, Dictionary<Guid, int> entityCounts) =
            BuildRegularWindowCounts(league.Settings, allLeagueFacts);

        SeasonStandingsResponseDto standings = SeasonStandingsCalculator.Calculate(
            summary.SeasonId,
            league.LeagueId,
            summary.SeasonNumber,
            summary.Name,
            summary.Status,
            league.Settings,
            summary.Rules,
            summary.RulesLocked,
            seasonFacts.Select(f => new SeasonMatchResultInput(
                f.RoomCode,
                f.CountsTowardStandings,
                f.IsVoided,
                f.EntityType,
                f.EntityId,
                f.EntityName,
                f.FinalPoints,
                f.FinalRank,
                f.PlayedAtUtc,
                f.ParticipantUserIds,
                f.IsSoloEntity)).ToArray(),
            membersByTeam,
            windowRooms,
            userCounts,
            entityCounts);

        return new SeasonDetailDto(summary, standings, roster, matches);
    }

    public async Task<SeasonCreateResult> CreateSeasonAsync(
        LeagueDetailDto league,
        CreateSeasonRequest request,
        CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(cancellationToken);

        int openCount = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT COUNT(*)::int FROM seasons WHERE league_id = @LeagueId AND status IN (0, 1);",
                new { league.LeagueId },
                tx,
                cancellationToken: cancellationToken));

        if (openCount > 0)
        {
            return new SeasonCreateResult(false, null, "season_already_open", "Archive the current season before starting a new one.");
        }

        int nextNumber = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition(
                "SELECT COALESCE(MAX(season_number), 0) + 1 FROM seasons WHERE league_id = @LeagueId;",
                new { league.LeagueId },
                tx,
                cancellationToken: cancellationToken));

        SeasonRulesDto baseRules = request.Rules is not null
            ? SeasonRulesNormalizer.Normalize(request.Rules)
            : DeserializeRules(await conn.ExecuteScalarAsync<string?>(
                new CommandDefinition(
                    "SELECT default_season_rules_json::text FROM leagues WHERE league_id = @LeagueId;",
                    new { league.LeagueId },
                    tx,
                    cancellationToken: cancellationToken)));

        string name = SeasonRulesNormalizer.NormalizeName(request.Name, nextNumber);
        int? targetWeeks = SeasonRulesNormalizer.NormalizeTargetWeeks(request.TargetWeeks);

        bool hasBackfillMatches = false;
        if (request.BackfillExistingMatches && nextNumber == 1)
        {
            int unattachedCounted = await conn.ExecuteScalarAsync<int>(
                new CommandDefinition(
                    "SELECT COUNT(*)::int FROM league_match_results WHERE league_id = @LeagueId AND season_id IS NULL AND counts_toward_standings = true AND is_voided = false;",
                    new { league.LeagueId },
                    tx,
                    cancellationToken: cancellationToken));
            hasBackfillMatches = unattachedCounted > 0;
        }

        SeasonStatus initialStatus = hasBackfillMatches ? SeasonStatus.Active : SeasonStatus.RegistrationOpen;
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset? lockedAt = hasBackfillMatches ? now : null;
        DateTimeOffset? activatedAt = hasBackfillMatches ? now : null;

        const string insertSql = """
            INSERT INTO seasons (
                league_id, season_number, name, status, rules_json,
                rules_locked_at_utc, starts_at_utc, ends_at_utc, target_weeks, activated_at_utc
            )
            VALUES (
                @LeagueId, @SeasonNumber, @Name, @Status, @RulesJson::jsonb,
                @RulesLockedAtUtc, @StartsAtUtc, @EndsAtUtc, @TargetWeeks, @ActivatedAtUtc
            )
            RETURNING season_id;
            """;

        Guid seasonId;
        try
        {
            seasonId = await conn.ExecuteScalarAsync<Guid>(
                new CommandDefinition(
                    insertSql,
                    new
                    {
                        league.LeagueId,
                        SeasonNumber = nextNumber,
                        Name = name,
                        Status = (int)initialStatus,
                        RulesJson = JsonSerializer.Serialize(baseRules, JsonOptions),
                        RulesLockedAtUtc = lockedAt,
                        request.StartsAtUtc,
                        request.EndsAtUtc,
                        TargetWeeks = targetWeeks,
                        ActivatedAtUtc = activatedAt
                    },
                    tx,
                    cancellationToken: cancellationToken));
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return new SeasonCreateResult(false, null, "season_already_open", "A season is already open for this league.");
        }

        if (request.BackfillExistingMatches && nextNumber == 1)
        {
            await conn.ExecuteAsync(
                new CommandDefinition(
                    "UPDATE league_match_results SET season_id = @SeasonId WHERE league_id = @LeagueId AND season_id IS NULL;",
                    new { SeasonId = seasonId, league.LeagueId },
                    tx,
                    cancellationToken: cancellationToken));
            await conn.ExecuteAsync(
                new CommandDefinition(
                    "UPDATE rooms SET season_id = @SeasonId WHERE league_id = @LeagueId AND season_id IS NULL;",
                    new { SeasonId = seasonId, league.LeagueId },
                    tx,
                    cancellationToken: cancellationToken));
        }

        if (baseRules.DefaultRosterCarryOver == SeasonRosterCarryOver.CarryOver)
        {
            await SeedCarryOverRosterAsync(conn, tx, league, seasonId, cancellationToken);
        }

        await tx.CommitAsync(cancellationToken);

        SeasonSummaryDto? created = (await ListSeasonsAsync(league.LeagueId, cancellationToken))
            .FirstOrDefault(s => s.SeasonId == seasonId);
        return new SeasonCreateResult(true, created);
    }

    public async Task<SeasonMutationResult> UpdateSeasonRulesAsync(
        Guid leagueId,
        Guid seasonId,
        UpdateSeasonRulesRequest request,
        CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        SeasonRow? existing = await conn.QuerySingleOrDefaultAsync<SeasonRow>(
            new CommandDefinition(
                """
                SELECT season_id AS SeasonId, league_id AS LeagueId, season_number AS SeasonNumber,
                       name AS Name, status AS Status, rules_json::text AS RulesJson,
                       rules_locked_at_utc AS RulesLockedAtUtc, starts_at_utc AS StartsAtUtc,
                       ends_at_utc AS EndsAtUtc, target_weeks AS TargetWeeks,
                       created_at_utc AS CreatedAtUtc, activated_at_utc AS ActivatedAtUtc,
                       archived_at_utc AS ArchivedAtUtc
                FROM seasons
                WHERE league_id = @LeagueId AND season_id = @SeasonId;
                """,
                new { LeagueId = leagueId, SeasonId = seasonId },
                cancellationToken: cancellationToken));

        if (existing is null)
        {
            return new SeasonMutationResult(false, null, "season_not_found", "Season not found.");
        }

        if (existing.Status == (int)SeasonStatus.Archived)
        {
            return new SeasonMutationResult(false, null, "season_archived", "Archived seasons cannot be modified.");
        }

        if (request.Rules is not null && existing.RulesLockedAtUtc.HasValue)
        {
            return new SeasonMutationResult(false, null, "rules_locked", "Season rules are locked once the first counted match completes.");
        }

        SeasonRulesDto rules = request.Rules is not null
            ? SeasonRulesNormalizer.Normalize(request.Rules)
            : DeserializeRules(existing.RulesJson);
        string name = request.Name is not null
            ? SeasonRulesNormalizer.NormalizeName(request.Name, existing.SeasonNumber)
            : existing.Name;
        int? targetWeeks = request.TargetWeeks.HasValue
            ? SeasonRulesNormalizer.NormalizeTargetWeeks(request.TargetWeeks)
            : existing.TargetWeeks;

        await conn.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE seasons
                SET name = @Name,
                    rules_json = @RulesJson::jsonb,
                    starts_at_utc = COALESCE(@StartsAtUtc, starts_at_utc),
                    ends_at_utc = COALESCE(@EndsAtUtc, ends_at_utc),
                    target_weeks = @TargetWeeks
                WHERE league_id = @LeagueId AND season_id = @SeasonId;
                """,
                new
                {
                    LeagueId = leagueId,
                    SeasonId = seasonId,
                    Name = name,
                    RulesJson = JsonSerializer.Serialize(rules, JsonOptions),
                    request.StartsAtUtc,
                    request.EndsAtUtc,
                    TargetWeeks = targetWeeks
                },
                cancellationToken: cancellationToken));

        SeasonSummaryDto? updated = (await ListSeasonsAsync(leagueId, cancellationToken))
            .FirstOrDefault(s => s.SeasonId == seasonId);
        return new SeasonMutationResult(true, updated);
    }

    public async Task<SeasonMutationResult> ActivateSeasonAsync(
        Guid leagueId,
        Guid seasonId,
        CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        int affected = await conn.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE seasons
                SET status = 1,
                    activated_at_utc = COALESCE(activated_at_utc, now())
                WHERE league_id = @LeagueId AND season_id = @SeasonId AND status = 0;
                """,
                new { LeagueId = leagueId, SeasonId = seasonId },
                cancellationToken: cancellationToken));

        if (affected == 0)
        {
            return new SeasonMutationResult(false, null, "invalid_season_state", "Only a RegistrationOpen season can be activated.");
        }

        SeasonSummaryDto? updated = (await ListSeasonsAsync(leagueId, cancellationToken))
            .FirstOrDefault(s => s.SeasonId == seasonId);
        return new SeasonMutationResult(true, updated);
    }

    public async Task<SeasonMutationResult> ArchiveSeasonAsync(
        LeagueDetailDto league,
        Guid seasonId,
        CancellationToken cancellationToken = default)
    {
        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        await using NpgsqlTransaction tx = await conn.BeginTransactionAsync(cancellationToken);

        SeasonRow? season = await conn.QuerySingleOrDefaultAsync<SeasonRow>(
            new CommandDefinition(
                """
                SELECT season_id AS SeasonId, league_id AS LeagueId, season_number AS SeasonNumber,
                       name AS Name, status AS Status, rules_json::text AS RulesJson,
                       rules_locked_at_utc AS RulesLockedAtUtc, starts_at_utc AS StartsAtUtc,
                       ends_at_utc AS EndsAtUtc, target_weeks AS TargetWeeks,
                       created_at_utc AS CreatedAtUtc, activated_at_utc AS ActivatedAtUtc,
                       archived_at_utc AS ArchivedAtUtc
                FROM seasons
                WHERE league_id = @LeagueId AND season_id = @SeasonId
                FOR UPDATE;
                """,
                new { league.LeagueId, SeasonId = seasonId },
                tx,
                cancellationToken: cancellationToken));

        if (season is null)
        {
            return new SeasonMutationResult(false, null, "season_not_found", "Season not found.");
        }

        if (season.Status == (int)SeasonStatus.Archived)
        {
            return new SeasonMutationResult(false, null, "already_archived", "This season is already archived.");
        }

        // Sync live team rosters into season_rosters one final time before freezing.
        if (league.Settings.CompetitionFormat == CompetitionFormat.Teams)
        {
            await SyncAllActiveTeamsToSeasonTxAsync(conn, tx, league.LeagueId, seasonId, cancellationToken);
        }

        SeasonRosterEntryDto[] roster = await LoadRosterAsync(conn, seasonId, cancellationToken, tx);
        LeagueMatchResultFact[] seasonFacts = await LoadSeasonMatchFactsAsync(conn, league.LeagueId, seasonId, cancellationToken, tx);

        Dictionary<Guid, IReadOnlyList<SeasonMemberInfo>> membersByTeam = roster
            .Where(r => r.EntityType == LeagueEntityType.Team && r.Status == SeasonRosterStatus.Active)
            .ToDictionary(
                r => r.EntityId,
                r => (IReadOnlyList<SeasonMemberInfo>)r.Members
                    .Select(m => new SeasonMemberInfo(m.UserId, m.DisplayName, m.Role))
                    .ToArray());

        SeasonStandingsResponseDto finalStandings = SeasonStandingsCalculator.Calculate(
            seasonId,
            league.LeagueId,
            season.SeasonNumber,
            season.Name,
            SeasonStatus.Archived,
            league.Settings,
            DeserializeRules(season.RulesJson),
            season.RulesLockedAtUtc.HasValue,
            seasonFacts.Select(f => new SeasonMatchResultInput(
                f.RoomCode,
                f.CountsTowardStandings,
                f.IsVoided,
                f.EntityType,
                f.EntityId,
                f.EntityName,
                f.FinalPoints,
                f.FinalRank,
                f.PlayedAtUtc,
                f.ParticipantUserIds,
                f.IsSoloEntity)).ToArray(),
            membersByTeam,
            [],
            new Dictionary<Guid, int>(),
            new Dictionary<Guid, int>());

        DateTimeOffset now = DateTimeOffset.UtcNow;

        if (finalStandings.CompletedCountedMatches > 0)
        {
            foreach (SeasonStandingsEntryDto champ in finalStandings.Entries.Where(e => e.Rank == 1))
            {
                Guid[] memberUserIds = champ.EntityType == LeagueEntityType.Player
                    ? [champ.EntityId]
                    : champ.ActiveMembers.Select(m => m.UserId).Distinct().ToArray();

                await conn.ExecuteAsync(
                    new CommandDefinition(
                        """
                        INSERT INTO season_champions (
                            season_id, entity_type, entity_id, league_id, entity_name,
                            final_points, awarded_at_utc, member_user_ids_json
                        )
                        VALUES (
                            @SeasonId, @EntityType, @EntityId, @LeagueId, @EntityName,
                            @FinalPoints, @AwardedAtUtc, @MembersJson::jsonb
                        )
                        ON CONFLICT (season_id, entity_type, entity_id) DO NOTHING;
                        """,
                        new
                        {
                            SeasonId = seasonId,
                            EntityType = (int)champ.EntityType,
                            champ.EntityId,
                            league.LeagueId,
                            champ.EntityName,
                            FinalPoints = champ.SeasonPoints,
                            AwardedAtUtc = now,
                            MembersJson = JsonSerializer.Serialize(memberUserIds)
                        },
                        tx,
                        cancellationToken: cancellationToken));
            }
        }

        await conn.ExecuteAsync(
            new CommandDefinition(
                """
                UPDATE seasons
                SET status = 2,
                    archived_at_utc = @Now
                WHERE league_id = @LeagueId AND season_id = @SeasonId;
                """,
                new { league.LeagueId, SeasonId = seasonId, Now = now },
                tx,
                cancellationToken: cancellationToken));

        await tx.CommitAsync(cancellationToken);

        SeasonSummaryDto? archived = (await ListSeasonsAsync(league.LeagueId, cancellationToken))
            .FirstOrDefault(s => s.SeasonId == seasonId);
        return new SeasonMutationResult(true, archived);
    }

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
                    MembersJson = JsonSerializer.Serialize(members, JsonOptions)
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

        SeasonRow? open = await conn.QuerySingleOrDefaultAsync<SeasonRow>(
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

    public async Task<IReadOnlyList<SeasonChampionDto>> ListDefendingChampionsAsync(
        Guid leagueId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                c.season_id AS SeasonId,
                c.league_id AS LeagueId,
                s.season_number AS SeasonNumber,
                s.name AS SeasonName,
                c.entity_type AS EntityType,
                c.entity_id AS EntityId,
                c.entity_name AS EntityName,
                c.final_points AS FinalPoints,
                c.awarded_at_utc AS AwardedAtUtc,
                c.member_user_ids_json::text AS MembersJson
            FROM season_champions c
            INNER JOIN seasons s ON s.season_id = c.season_id
            WHERE c.league_id = @LeagueId
              AND s.season_number = (
                  SELECT MAX(s2.season_number)
                  FROM seasons s2
                  INNER JOIN season_champions c2 ON c2.season_id = s2.season_id
                  WHERE s2.league_id = @LeagueId
              )
            ORDER BY c.entity_name ASC;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        IEnumerable<ChampionRow> rows = await conn.QueryAsync<ChampionRow>(
            new CommandDefinition(sql, new { LeagueId = leagueId }, cancellationToken: cancellationToken));

        return rows.Select(MapChampion).ToArray();
    }

    public async Task<IReadOnlyList<ProfileSeasonTrophyDto>> ListProfileTrophiesAsync(
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT
                c.season_id AS SeasonId,
                c.league_id AS LeagueId,
                l.name AS LeagueName,
                l.slug AS LeagueSlug,
                s.season_number AS SeasonNumber,
                s.name AS SeasonName,
                c.entity_type AS EntityType,
                c.entity_id AS EntityId,
                c.entity_name AS EntityName,
                c.final_points AS FinalPoints,
                c.awarded_at_utc AS AwardedAtUtc
            FROM season_champions c
            INNER JOIN seasons s ON s.season_id = c.season_id
            INNER JOIN leagues l ON l.league_id = c.league_id
            WHERE (c.entity_type = 0 AND c.entity_id = @UserId)
               OR (c.member_user_ids_json @> to_jsonb(ARRAY[@UserIdStr]))
            ORDER BY c.awarded_at_utc DESC;
            """;

        await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
        IEnumerable<ProfileTrophyRow> rows = await conn.QueryAsync<ProfileTrophyRow>(
            new CommandDefinition(sql, new { UserId = userId, UserIdStr = userId.ToString() }, cancellationToken: cancellationToken));

        return rows.Select(r => new ProfileSeasonTrophyDto(
            r.SeasonId,
            r.LeagueId,
            r.LeagueName,
            r.LeagueSlug,
            r.SeasonNumber,
            r.SeasonName,
            (LeagueEntityType)r.EntityType,
            r.EntityId,
            r.EntityName,
            r.FinalPoints,
            ToUtcOffset(r.AwardedAtUtc))).ToArray();
    }

    private static async Task SeedCarryOverRosterAsync(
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

    private static async Task SyncAllActiveTeamsToSeasonTxAsync(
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

    private static async Task SyncSingleTeamToSeasonTxAsync(
        NpgsqlConnection conn,
        NpgsqlTransaction? tx,
        Guid leagueId,
        Guid seasonId,
        Guid teamId,
        CancellationToken ct)
    {
        TeamSyncRow? team = await conn.QuerySingleOrDefaultAsync<TeamSyncRow>(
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

        IEnumerable<TeamMemberSyncRow> memberRows = await conn.QueryAsync<TeamMemberSyncRow>(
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
            .Select(m => new SeasonRosterMemberDto(m.UserId, m.DisplayName, (LeagueTeamRole)m.Role, ToUtcOffset(m.JoinedAtUtc)))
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
                    MembersJson = JsonSerializer.Serialize(members, JsonOptions)
                },
                tx,
                cancellationToken: ct));
    }

    private static async Task<Dictionary<Guid, List<SeasonChampionDto>>> LoadChampionsBySeasonAsync(
        NpgsqlConnection conn,
        Guid leagueId,
        CancellationToken ct)
    {
        IEnumerable<ChampionRow> rows = await conn.QueryAsync<ChampionRow>(
            new CommandDefinition(
                """
                SELECT
                    c.season_id AS SeasonId,
                    c.league_id AS LeagueId,
                    s.season_number AS SeasonNumber,
                    s.name AS SeasonName,
                    c.entity_type AS EntityType,
                    c.entity_id AS EntityId,
                    c.entity_name AS EntityName,
                    c.final_points AS FinalPoints,
                    c.awarded_at_utc AS AwardedAtUtc,
                    c.member_user_ids_json::text AS MembersJson
                FROM season_champions c
                INNER JOIN seasons s ON s.season_id = c.season_id
                WHERE c.league_id = @LeagueId
                ORDER BY c.entity_name ASC;
                """,
                new { LeagueId = leagueId },
                cancellationToken: ct));

        Dictionary<Guid, List<SeasonChampionDto>> map = [];
        foreach (ChampionRow r in rows)
        {
            if (!map.TryGetValue(r.SeasonId, out List<SeasonChampionDto>? list))
            {
                list = [];
                map[r.SeasonId] = list;
            }
            list.Add(MapChampion(r));
        }

        return map;
    }

    private static async Task<SeasonRosterEntryDto[]> LoadRosterAsync(
        NpgsqlConnection conn,
        Guid seasonId,
        CancellationToken ct,
        NpgsqlTransaction? tx = null)
    {
        IEnumerable<RosterRow> rows = await conn.QueryAsync<RosterRow>(
            new CommandDefinition(
                """
                SELECT
                    season_id AS SeasonId,
                    entity_type AS EntityType,
                    entity_id AS EntityId,
                    entity_name AS EntityName,
                    is_solo_entity AS IsSoloEntity,
                    status AS Status,
                    members_json::text AS MembersJson,
                    updated_at_utc AS UpdatedAtUtc
                FROM season_rosters
                WHERE season_id = @SeasonId
                ORDER BY status ASC, entity_name ASC;
                """,
                new { SeasonId = seasonId },
                tx,
                cancellationToken: ct));

        return rows.Select(r => new SeasonRosterEntryDto(
            r.SeasonId,
            (LeagueEntityType)r.EntityType,
            r.EntityId,
            r.EntityName,
            r.IsSoloEntity,
            (SeasonRosterStatus)r.Status,
            DeserializeMembers(r.MembersJson),
            ToUtcOffset(r.UpdatedAtUtc))).ToArray();
    }

    private static async Task<LeagueMatchResultFact[]> LoadSeasonMatchFactsAsync(
        NpgsqlConnection conn,
        Guid leagueId,
        Guid seasonId,
        CancellationToken ct,
        NpgsqlTransaction? tx = null)
    {
        const string sql = """
            SELECT
                r.room_code AS RoomCode,
                r.entity_type AS EntityType,
                r.entity_id AS EntityId,
                r.counts_toward_standings AS CountsTowardStandings,
                r.competition_format AS CompetitionFormat,
                r.entity_name AS EntityName,
                r.final_points AS FinalPoints,
                r.final_rank AS FinalRank,
                r.played_at_utc AS PlayedAtUtc,
                r.participants_json::text AS ParticipantsJson,
                r.season_id AS SeasonId,
                r.is_voided AS IsVoided,
                r.void_reason AS VoidReason,
                r.voided_at_utc AS VoidedAtUtc,
                COALESCE(t.is_solo_entity, false) AS IsSoloEntity
            FROM league_match_results r
            LEFT JOIN league_teams t ON r.entity_type = 1 AND t.team_id = r.entity_id
            WHERE r.league_id = @LeagueId AND r.season_id = @SeasonId
            ORDER BY r.played_at_utc DESC;
            """;

        IEnumerable<MatchFactRow> rows = await conn.QueryAsync<MatchFactRow>(
            new CommandDefinition(sql, new { LeagueId = leagueId, SeasonId = seasonId }, tx, cancellationToken: ct));

        return rows.Select(r => MapMatchFact(leagueId, r)).ToArray();
    }

    private static async Task<LeagueMatchResultFact[]> LoadAllLeagueMatchFactsAsync(
        NpgsqlConnection conn,
        Guid leagueId,
        CancellationToken ct)
    {
        const string sql = """
            SELECT
                r.room_code AS RoomCode,
                r.entity_type AS EntityType,
                r.entity_id AS EntityId,
                r.counts_toward_standings AS CountsTowardStandings,
                r.competition_format AS CompetitionFormat,
                r.entity_name AS EntityName,
                r.final_points AS FinalPoints,
                r.final_rank AS FinalRank,
                r.played_at_utc AS PlayedAtUtc,
                r.participants_json::text AS ParticipantsJson,
                r.season_id AS SeasonId,
                r.is_voided AS IsVoided,
                r.void_reason AS VoidReason,
                r.voided_at_utc AS VoidedAtUtc,
                false AS IsSoloEntity
            FROM league_match_results r
            WHERE r.league_id = @LeagueId AND r.is_voided = false
            ORDER BY r.played_at_utc DESC;
            """;

        IEnumerable<MatchFactRow> rows = await conn.QueryAsync<MatchFactRow>(
            new CommandDefinition(sql, new { LeagueId = leagueId }, cancellationToken: ct));

        return rows.Select(r => MapMatchFact(leagueId, r)).ToArray();
    }

    private static (IReadOnlyList<string> WindowRooms, Dictionary<Guid, int> UserCounts, Dictionary<Guid, int> EntityCounts)
        BuildRegularWindowCounts(LeagueSettingsDto settings, IReadOnlyList<LeagueMatchResultFact> allNonVoidedFacts)
    {
        LeagueEntityType targetType = settings.CompetitionFormat == CompetitionFormat.Teams
            ? LeagueEntityType.Team
            : LeagueEntityType.Player;
        LeagueMatchResultFact[] relevant = allNonVoidedFacts
            .Where(f => f.EntityType == targetType && !f.IsVoided)
            .ToArray();

        IReadOnlyList<string> windowRooms = RegularBadgeEvaluator.SelectWindowRoomCodes(
            relevant.Select(f => (f.RoomCode, f.CountsTowardStandings, f.PlayedAtUtc)),
            settings);
        HashSet<string> windowSet = new(windowRooms, StringComparer.OrdinalIgnoreCase);

        Dictionary<Guid, HashSet<string>> userRooms = [];
        Dictionary<Guid, HashSet<string>> entityRooms = [];
        foreach (LeagueMatchResultFact fact in relevant)
        {
            if (!windowSet.Contains(fact.RoomCode))
            {
                continue;
            }

            if (!entityRooms.TryGetValue(fact.EntityId, out HashSet<string>? eSet))
            {
                eSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                entityRooms[fact.EntityId] = eSet;
            }
            eSet.Add(fact.RoomCode);

            if (fact.EntityType == LeagueEntityType.Player && fact.EntityId != Guid.Empty)
            {
                if (!userRooms.TryGetValue(fact.EntityId, out HashSet<string>? uSet))
                {
                    uSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    userRooms[fact.EntityId] = uSet;
                }
                uSet.Add(fact.RoomCode);
            }

            foreach (Guid uid in fact.ParticipantUserIds)
            {
                if (uid == Guid.Empty) continue;
                if (!userRooms.TryGetValue(uid, out HashSet<string>? uSet))
                {
                    uSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    userRooms[uid] = uSet;
                }
                uSet.Add(fact.RoomCode);
            }
        }

        return (
            windowRooms,
            userRooms.ToDictionary(k => k.Key, v => v.Value.Count),
            entityRooms.ToDictionary(k => k.Key, v => v.Value.Count));
    }

    private static SeasonSummaryDto MapSummary(SeasonRow r, IReadOnlyList<SeasonChampionDto> champions) =>
        new(
            r.SeasonId,
            r.LeagueId,
            r.SeasonNumber,
            r.Name,
            (SeasonStatus)r.Status,
            DeserializeRules(r.RulesJson),
            r.RulesLockedAtUtc.HasValue,
            r.RulesLockedAtUtc.HasValue ? ToUtcOffset(r.RulesLockedAtUtc.Value) : null,
            r.StartsAtUtc.HasValue ? ToUtcOffset(r.StartsAtUtc.Value) : null,
            r.EndsAtUtc.HasValue ? ToUtcOffset(r.EndsAtUtc.Value) : null,
            r.TargetWeeks,
            ToUtcOffset(r.CreatedAtUtc),
            r.ActivatedAtUtc.HasValue ? ToUtcOffset(r.ActivatedAtUtc.Value) : null,
            r.ArchivedAtUtc.HasValue ? ToUtcOffset(r.ArchivedAtUtc.Value) : null,
            r.CountedMatches,
            r.RosterCount,
            champions);

    private static SeasonChampionDto MapChampion(ChampionRow r) =>
        new(
            r.SeasonId,
            r.LeagueId,
            r.SeasonNumber,
            r.SeasonName,
            (LeagueEntityType)r.EntityType,
            r.EntityId,
            r.EntityName,
            r.FinalPoints,
            ToUtcOffset(r.AwardedAtUtc),
            DeserializeGuidList(r.MembersJson));

    private static LeagueMatchResultFact MapMatchFact(Guid leagueId, MatchFactRow r) =>
        new(
            r.RoomCode,
            leagueId,
            r.CountsTowardStandings,
            (CompetitionFormat)r.CompetitionFormat,
            (LeagueEntityType)r.EntityType,
            r.EntityId,
            r.EntityName,
            r.FinalPoints,
            r.FinalRank,
            ToUtcOffset(r.PlayedAtUtc),
            DeserializeGuidList(r.ParticipantsJson),
            r.IsSoloEntity,
            r.SeasonId,
            r.IsVoided,
            r.VoidReason,
            r.VoidedAtUtc.HasValue ? ToUtcOffset(r.VoidedAtUtc.Value) : null);

    private static SeasonRulesDto DeserializeRules(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return SeasonRulesDto.Default;
        }

        try
        {
            return SeasonRulesNormalizer.Normalize(JsonSerializer.Deserialize<SeasonRulesDto>(json, JsonOptions));
        }
        catch (JsonException)
        {
            return SeasonRulesDto.Default;
        }
    }

    private static IReadOnlyList<SeasonRosterMemberDto> DeserializeMembers(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<SeasonRosterMemberDto[]>(json, JsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static IReadOnlyList<Guid> DeserializeGuidList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<Guid[]>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static DateTimeOffset ToUtcOffset(DateTime value) =>
        new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    private sealed class SeasonRow
    {
        public Guid SeasonId { get; set; }
        public Guid LeagueId { get; set; }
        public int SeasonNumber { get; set; }
        public string Name { get; set; } = string.Empty;
        public int Status { get; set; }
        public string? RulesJson { get; set; }
        public DateTime? RulesLockedAtUtc { get; set; }
        public DateTime? StartsAtUtc { get; set; }
        public DateTime? EndsAtUtc { get; set; }
        public int? TargetWeeks { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public DateTime? ActivatedAtUtc { get; set; }
        public DateTime? ArchivedAtUtc { get; set; }
        public int CountedMatches { get; set; }
        public int RosterCount { get; set; }
    }

    private sealed class RosterRow
    {
        public Guid SeasonId { get; set; }
        public int EntityType { get; set; }
        public Guid EntityId { get; set; }
        public string EntityName { get; set; } = string.Empty;
        public bool IsSoloEntity { get; set; }
        public int Status { get; set; }
        public string? MembersJson { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }

    private sealed class ChampionRow
    {
        public Guid SeasonId { get; set; }
        public Guid LeagueId { get; set; }
        public int SeasonNumber { get; set; }
        public string SeasonName { get; set; } = string.Empty;
        public int EntityType { get; set; }
        public Guid EntityId { get; set; }
        public string EntityName { get; set; } = string.Empty;
        public long FinalPoints { get; set; }
        public DateTime AwardedAtUtc { get; set; }
        public string? MembersJson { get; set; }
    }

    private sealed class ProfileTrophyRow
    {
        public Guid SeasonId { get; set; }
        public Guid LeagueId { get; set; }
        public string LeagueName { get; set; } = string.Empty;
        public string LeagueSlug { get; set; } = string.Empty;
        public int SeasonNumber { get; set; }
        public string SeasonName { get; set; } = string.Empty;
        public int EntityType { get; set; }
        public Guid EntityId { get; set; }
        public string EntityName { get; set; } = string.Empty;
        public long FinalPoints { get; set; }
        public DateTime AwardedAtUtc { get; set; }
    }

    private sealed class TeamSyncRow
    {
        public Guid TeamId { get; set; }
        public string Name { get; set; } = string.Empty;
        public bool IsSoloEntity { get; set; }
        public bool IsArchived { get; set; }
    }

    private sealed class TeamMemberSyncRow
    {
        public Guid UserId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public int Role { get; set; }
        public DateTime JoinedAtUtc { get; set; }
    }

    private sealed class MatchFactRow
    {
        public string RoomCode { get; set; } = string.Empty;
        public int EntityType { get; set; }
        public Guid EntityId { get; set; }
        public bool CountsTowardStandings { get; set; }
        public int CompetitionFormat { get; set; }
        public string EntityName { get; set; } = string.Empty;
        public int FinalPoints { get; set; }
        public int FinalRank { get; set; }
        public DateTime PlayedAtUtc { get; set; }
        public string? ParticipantsJson { get; set; }
        public Guid? SeasonId { get; set; }
        public bool IsVoided { get; set; }
        public string? VoidReason { get; set; }
        public DateTime? VoidedAtUtc { get; set; }
        public bool IsSoloEntity { get; set; }
    }
}
