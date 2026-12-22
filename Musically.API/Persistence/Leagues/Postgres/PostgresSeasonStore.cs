using System.Text.Json;
using System.Text.Json.Serialization;
using Dapper;
using Musically.API.Contracts;
using Musically.API.Game.Leagues;
using Npgsql;

namespace Musically.API.Persistence.Leagues.Postgres;

public sealed class PostgresSeasonStore(NpgsqlDataSource dataSource) : ISeasonStore
{
    private readonly PostgresSeasonQueryReader _queries = new(dataSource);
    private readonly PostgresSeasonRosterSync _rosterSync = new(dataSource);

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

        return PostgresSeasonRowMappers.DeserializeRules(json);
    }

    public async Task<SeasonRulesDto> UpdateDefaultSeasonRulesAsync(
        Guid leagueId,
        SeasonRulesDto rules,
        CancellationToken cancellationToken = default)
    {
        SeasonRulesDto normalized = SeasonRulesNormalizer.Normalize(rules);
        string json = JsonSerializer.Serialize(normalized, PostgresSeasonRowMappers.JsonOptions);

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
            : PostgresSeasonRowMappers.DeserializeRules(await conn.ExecuteScalarAsync<string?>(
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
                        RulesJson = JsonSerializer.Serialize(baseRules, PostgresSeasonRowMappers.JsonOptions),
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
            await PostgresSeasonRosterSync.SeedCarryOverRosterAsync(conn, tx, league, seasonId, cancellationToken);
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
        PostgresSeasonRowMappers.SeasonRow? existing = await conn.QuerySingleOrDefaultAsync<PostgresSeasonRowMappers.SeasonRow>(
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
            : PostgresSeasonRowMappers.DeserializeRules(existing.RulesJson);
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
                    RulesJson = JsonSerializer.Serialize(rules, PostgresSeasonRowMappers.JsonOptions),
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

        PostgresSeasonRowMappers.SeasonRow? season = await conn.QuerySingleOrDefaultAsync<PostgresSeasonRowMappers.SeasonRow>(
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
            await PostgresSeasonRosterSync.SyncAllActiveTeamsToSeasonTxAsync(conn, tx, league.LeagueId, seasonId, cancellationToken);
        }

        SeasonRosterEntryDto[] roster = await PostgresSeasonQueryReader.LoadRosterAsync(conn, seasonId, cancellationToken, tx);
        LeagueMatchResultFact[] seasonFacts = await PostgresSeasonQueryReader.LoadSeasonMatchFactsAsync(conn, league.LeagueId, seasonId, cancellationToken, tx);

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
            PostgresSeasonRowMappers.DeserializeRules(season.RulesJson),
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


    public Task<IReadOnlyList<SeasonSummaryDto>> ListSeasonsAsync(Guid leagueId, CancellationToken cancellationToken) =>
        _queries.ListSeasonsAsync(leagueId, cancellationToken);

    public Task<SeasonSummaryDto?> GetOpenSeasonAsync(Guid leagueId, CancellationToken cancellationToken) =>
        _queries.GetOpenSeasonAsync(leagueId, cancellationToken);

    public Task<SeasonDetailDto?> GetSeasonDetailAsync(LeagueDetailDto league, Guid seasonId, CancellationToken cancellationToken) =>
        _queries.GetSeasonDetailAsync(league, seasonId, cancellationToken);

    public Task<IReadOnlyList<SeasonChampionDto>> ListDefendingChampionsAsync(Guid leagueId, CancellationToken cancellationToken) =>
        _queries.ListDefendingChampionsAsync(leagueId, cancellationToken);

    public Task<IReadOnlyList<ProfileSeasonTrophyDto>> ListProfileTrophiesAsync(Guid userId, CancellationToken cancellationToken) =>
        _queries.ListProfileTrophiesAsync(userId, cancellationToken);

    public Task<bool> RegisterRosterEntityAsync(
        LeagueDetailDto league,
        Guid seasonId,
        LeagueEntityType entityType,
        Guid entityId,
        string displayName,
        bool isSoloEntity,
        IReadOnlyList<SeasonRosterMemberDto> members,
        CancellationToken cancellationToken) =>
        _rosterSync.RegisterRosterEntityAsync(league, seasonId, entityType, entityId, displayName, isSoloEntity, members, cancellationToken);

    public Task SyncOpenSeasonRosterForTeamAsync(Guid leagueId, Guid teamId, CancellationToken cancellationToken) =>
        _rosterSync.SyncOpenSeasonRosterForTeamAsync(leagueId, teamId, cancellationToken);

    public Task<Guid?> AttachAndLockOnMatchCompletedAsync(
        LeagueDetailDto league,
        string roomCode,
        bool countsTowardStandings,
        IReadOnlyList<LeagueMatchResultFact> matchFacts,
        CancellationToken cancellationToken) =>
        _rosterSync.AttachAndLockOnMatchCompletedAsync(league, roomCode, countsTowardStandings, matchFacts, cancellationToken);

    public Task<bool> SetMatchVoidedAsync(Guid leagueId, string roomCode, bool isVoided, string? reason, Guid actorUserId, CancellationToken cancellationToken) =>
        _rosterSync.SetMatchVoidedAsync(leagueId, roomCode, isVoided, reason, actorUserId, cancellationToken);
}
