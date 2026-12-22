using System.Collections.Concurrent;
using Musically.API.Contracts;
using Musically.API.Game.Leagues;

namespace Musically.API.Persistence.Leagues.InMemory;

public sealed class InMemorySeasonStore(
    ILeagueStandingsStore standingsStore,
    ILeagueTeamStore teamStore) : ISeasonStore
{
    private readonly ConcurrentDictionary<Guid, SeasonRulesDto> _defaultRules = new();
    private readonly ConcurrentDictionary<Guid, SeasonRecord> _seasons = new();
    private readonly ConcurrentDictionary<(Guid SeasonId, LeagueEntityType EntityType, Guid EntityId), SeasonRosterEntryDto> _rosters = new();
    private readonly ConcurrentDictionary<(Guid SeasonId, LeagueEntityType EntityType, Guid EntityId), SeasonChampionDto> _champions = new();

    public Task<SeasonRulesDto> GetDefaultSeasonRulesAsync(Guid leagueId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_defaultRules.GetValueOrDefault(leagueId, SeasonRulesDto.Default));

    public Task<SeasonRulesDto> UpdateDefaultSeasonRulesAsync(
        Guid leagueId,
        SeasonRulesDto rules,
        CancellationToken cancellationToken = default)
    {
        SeasonRulesDto normalized = SeasonRulesNormalizer.Normalize(rules);
        _defaultRules[leagueId] = normalized;
        return Task.FromResult(normalized);
    }

    public Task<IReadOnlyList<SeasonSummaryDto>> ListSeasonsAsync(Guid leagueId, CancellationToken cancellationToken = default)
    {
        SeasonSummaryDto[] list = _seasons.Values
            .Where(s => s.LeagueId == leagueId)
            .OrderByDescending(s => s.SeasonNumber)
            .Select(ToSummary)
            .ToArray();
        return Task.FromResult<IReadOnlyList<SeasonSummaryDto>>(list);
    }

    public Task<SeasonSummaryDto?> GetOpenSeasonAsync(Guid leagueId, CancellationToken cancellationToken = default)
    {
        SeasonRecord? open = _seasons.Values.FirstOrDefault(s => s.LeagueId == leagueId && s.Status != SeasonStatus.Archived);
        return Task.FromResult(open is null ? null : ToSummary(open));
    }

    public Task<SeasonDetailDto?> GetSeasonDetailAsync(
        LeagueDetailDto league,
        Guid seasonId,
        CancellationToken cancellationToken = default)
    {
        if (!_seasons.TryGetValue(seasonId, out SeasonRecord? season) || season.LeagueId != league.LeagueId)
        {
            return Task.FromResult<SeasonDetailDto?>(null);
        }

        IReadOnlyList<LeagueMatchResultFact> allFacts = GetLeagueFacts(league.LeagueId);
        LeagueMatchResultFact[] seasonFacts = allFacts.Where(f => f.SeasonId == seasonId).ToArray();
        SeasonRosterEntryDto[] roster = _rosters.Values
            .Where(r => r.SeasonId == seasonId)
            .OrderBy(r => r.Status)
            .ThenBy(r => r.EntityName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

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

        SeasonStandingsResponseDto standings = SeasonStandingsCalculator.Calculate(
            seasonId,
            league.LeagueId,
            season.SeasonNumber,
            season.Name,
            season.Status,
            league.Settings,
            season.Rules,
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

        return Task.FromResult<SeasonDetailDto?>(new SeasonDetailDto(ToSummary(season), standings, roster, matches));
    }

    public async Task<SeasonCreateResult> CreateSeasonAsync(
        LeagueDetailDto league,
        CreateSeasonRequest request,
        CancellationToken cancellationToken = default)
    {
        if (_seasons.Values.Any(s => s.LeagueId == league.LeagueId && s.Status != SeasonStatus.Archived))
        {
            return new SeasonCreateResult(false, null, "season_already_open", "Archive the current season before starting a new one.");
        }

        int nextNumber = _seasons.Values
            .Where(s => s.LeagueId == league.LeagueId)
            .Select(s => s.SeasonNumber)
            .DefaultIfEmpty(0)
            .Max() + 1;

        SeasonRulesDto rules = request.Rules is not null
            ? SeasonRulesNormalizer.Normalize(request.Rules)
            : _defaultRules.GetValueOrDefault(league.LeagueId, SeasonRulesDto.Default);

        Guid seasonId = Guid.NewGuid();
        bool hasBackfill = false;
        if (request.BackfillExistingMatches && nextNumber == 1 && standingsStore is InMemoryLeagueStandingsStore memStandings)
        {
            IReadOnlyList<LeagueMatchResultFact> existing = memStandings.GetAllForLeague(league.LeagueId);
            hasBackfill = existing.Any(f => f.SeasonId is null && f.CountsTowardStandings && !f.IsVoided);
            memStandings.AttachSeasonToMatches(league.LeagueId, seasonId);
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        SeasonRecord rec = new()
        {
            SeasonId = seasonId,
            LeagueId = league.LeagueId,
            SeasonNumber = nextNumber,
            Name = SeasonRulesNormalizer.NormalizeName(request.Name, nextNumber),
            Status = hasBackfill ? SeasonStatus.Active : SeasonStatus.RegistrationOpen,
            Rules = rules,
            RulesLockedAtUtc = hasBackfill ? now : null,
            StartsAtUtc = request.StartsAtUtc,
            EndsAtUtc = request.EndsAtUtc,
            TargetWeeks = SeasonRulesNormalizer.NormalizeTargetWeeks(request.TargetWeeks),
            CreatedAtUtc = now,
            ActivatedAtUtc = hasBackfill ? now : null
        };
        _seasons[seasonId] = rec;

        if (rules.DefaultRosterCarryOver == SeasonRosterCarryOver.CarryOver &&
            league.Settings.CompetitionFormat == CompetitionFormat.Teams)
        {
            IReadOnlyList<LeagueTeamDto> teams = await teamStore.ListTeamsAsync(league.LeagueId, null, true, cancellationToken);
            foreach (LeagueTeamDto t in teams.Where(t => !t.IsArchived))
            {
                _rosters[(seasonId, LeagueEntityType.Team, t.TeamId)] = new SeasonRosterEntryDto(
                    seasonId,
                    LeagueEntityType.Team,
                    t.TeamId,
                    t.Name,
                    t.IsSoloEntity,
                    SeasonRosterStatus.Active,
                    t.Members.Select(m => new SeasonRosterMemberDto(m.UserId, m.DisplayName, m.Role, m.JoinedAtUtc)).ToArray(),
                    now);
            }
        }

        return new SeasonCreateResult(true, ToSummary(rec));
    }

    public Task<SeasonMutationResult> UpdateSeasonRulesAsync(
        Guid leagueId,
        Guid seasonId,
        UpdateSeasonRulesRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_seasons.TryGetValue(seasonId, out SeasonRecord? season) || season.LeagueId != leagueId)
        {
            return Task.FromResult(new SeasonMutationResult(false, null, "season_not_found", "Season not found."));
        }

        if (season.Status == SeasonStatus.Archived)
        {
            return Task.FromResult(new SeasonMutationResult(false, null, "season_archived", "Archived seasons cannot be modified."));
        }

        if (request.Rules is not null && season.RulesLockedAtUtc.HasValue)
        {
            return Task.FromResult(new SeasonMutationResult(false, null, "rules_locked", "Season rules are locked once the first counted match completes."));
        }

        if (request.Rules is not null)
        {
            season.Rules = SeasonRulesNormalizer.Normalize(request.Rules);
        }

        if (request.Name is not null)
        {
            season.Name = SeasonRulesNormalizer.NormalizeName(request.Name, season.SeasonNumber);
        }

        if (request.StartsAtUtc.HasValue) season.StartsAtUtc = request.StartsAtUtc;
        if (request.EndsAtUtc.HasValue) season.EndsAtUtc = request.EndsAtUtc;
        if (request.TargetWeeks.HasValue) season.TargetWeeks = SeasonRulesNormalizer.NormalizeTargetWeeks(request.TargetWeeks);

        return Task.FromResult(new SeasonMutationResult(true, ToSummary(season)));
    }

    public Task<SeasonMutationResult> ActivateSeasonAsync(Guid leagueId, Guid seasonId, CancellationToken cancellationToken = default)
    {
        if (!_seasons.TryGetValue(seasonId, out SeasonRecord? season) || season.LeagueId != leagueId || season.Status != SeasonStatus.RegistrationOpen)
        {
            return Task.FromResult(new SeasonMutationResult(false, null, "invalid_season_state", "Only a RegistrationOpen season can be activated."));
        }

        season.Status = SeasonStatus.Active;
        season.ActivatedAtUtc ??= DateTimeOffset.UtcNow;
        return Task.FromResult(new SeasonMutationResult(true, ToSummary(season)));
    }

    public async Task<SeasonMutationResult> ArchiveSeasonAsync(
        LeagueDetailDto league,
        Guid seasonId,
        CancellationToken cancellationToken = default)
    {
        if (!_seasons.TryGetValue(seasonId, out SeasonRecord? season) || season.LeagueId != league.LeagueId)
        {
            return new SeasonMutationResult(false, null, "season_not_found", "Season not found.");
        }

        if (season.Status == SeasonStatus.Archived)
        {
            return new SeasonMutationResult(false, null, "already_archived", "This season is already archived.");
        }

        SeasonDetailDto? detail = await GetSeasonDetailAsync(league, seasonId, cancellationToken);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (detail is not null && detail.Standings.CompletedCountedMatches > 0)
        {
            foreach (SeasonStandingsEntryDto champ in detail.Standings.Entries.Where(e => e.Rank == 1))
            {
                Guid[] memberIds = champ.EntityType == LeagueEntityType.Player
                    ? [champ.EntityId]
                    : champ.ActiveMembers.Select(m => m.UserId).Distinct().ToArray();
                _champions[(seasonId, champ.EntityType, champ.EntityId)] = new SeasonChampionDto(
                    seasonId,
                    league.LeagueId,
                    season.SeasonNumber,
                    season.Name,
                    champ.EntityType,
                    champ.EntityId,
                    champ.EntityName,
                    champ.SeasonPoints,
                    now,
                    memberIds);
            }
        }

        season.Status = SeasonStatus.Archived;
        season.ArchivedAtUtc = now;
        return new SeasonMutationResult(true, ToSummary(season));
    }

    public Task<bool> RegisterRosterEntityAsync(
        LeagueDetailDto league,
        Guid seasonId,
        LeagueEntityType entityType,
        Guid entityId,
        string entityName,
        bool isSoloEntity,
        IReadOnlyList<SeasonRosterMemberDto> members,
        CancellationToken cancellationToken = default)
    {
        if (!_seasons.TryGetValue(seasonId, out SeasonRecord? season) || season.LeagueId != league.LeagueId || season.Status == SeasonStatus.Archived)
        {
            return Task.FromResult(false);
        }

        _rosters[(seasonId, entityType, entityId)] = new SeasonRosterEntryDto(
            seasonId,
            entityType,
            entityId,
            entityName,
            isSoloEntity,
            SeasonRosterStatus.Active,
            members,
            DateTimeOffset.UtcNow);
        return Task.FromResult(true);
    }

    public async Task SyncOpenSeasonRosterForTeamAsync(Guid leagueId, Guid teamId, CancellationToken cancellationToken = default)
    {
        SeasonRecord? open = _seasons.Values.FirstOrDefault(s => s.LeagueId == leagueId && s.Status != SeasonStatus.Archived);
        if (open is null)
        {
            return;
        }

        IReadOnlyList<LeagueTeamDto> teams = await teamStore.ListTeamsAsync(leagueId, null, true, cancellationToken);
        LeagueTeamDto? team = teams.FirstOrDefault(t => t.TeamId == teamId);
        if (team is null)
        {
            return;
        }

        _rosters[(open.SeasonId, LeagueEntityType.Team, teamId)] = new SeasonRosterEntryDto(
            open.SeasonId,
            LeagueEntityType.Team,
            team.TeamId,
            team.Name,
            team.IsSoloEntity,
            team.IsArchived ? SeasonRosterStatus.Withdrawn : SeasonRosterStatus.Active,
            team.IsArchived ? [] : team.Members.Select(m => new SeasonRosterMemberDto(m.UserId, m.DisplayName, m.Role, m.JoinedAtUtc)).ToArray(),
            DateTimeOffset.UtcNow);
    }

    public async Task<Guid?> AttachAndLockOnMatchCompletedAsync(
        LeagueDetailDto league,
        string roomCode,
        bool countsTowardStandings,
        IReadOnlyList<LeagueMatchResultFact> facts,
        CancellationToken cancellationToken = default)
    {
        SeasonRecord? open = _seasons.Values.FirstOrDefault(s => s.LeagueId == league.LeagueId && s.Status != SeasonStatus.Archived);
        if (open is null)
        {
            return null;
        }

        if (standingsStore is InMemoryLeagueStandingsStore memStandings)
        {
            memStandings.AttachSeasonToMatches(league.LeagueId, open.SeasonId, roomCode);
        }

        if (countsTowardStandings)
        {
            open.Status = SeasonStatus.Active;
            open.ActivatedAtUtc ??= DateTimeOffset.UtcNow;
            open.RulesLockedAtUtc ??= DateTimeOffset.UtcNow;
        }

        if (league.Settings.LeagueAutoEnroll)
        {
            foreach (LeagueMatchResultFact fact in facts)
            {
                if (fact.EntityType == LeagueEntityType.Team)
                {
                    await SyncOpenSeasonRosterForTeamAsync(league.LeagueId, fact.EntityId, cancellationToken);
                }
                else
                {
                    _rosters[(open.SeasonId, LeagueEntityType.Player, fact.EntityId)] = new SeasonRosterEntryDto(
                        open.SeasonId,
                        LeagueEntityType.Player,
                        fact.EntityId,
                        fact.EntityName,
                        true,
                        SeasonRosterStatus.Active,
                        [],
                        DateTimeOffset.UtcNow);
                }
            }
        }

        return open.SeasonId;
    }

    public Task<bool> SetMatchVoidedAsync(
        Guid leagueId,
        string roomCode,
        bool isVoided,
        string? reason,
        Guid actorUserId,
        CancellationToken cancellationToken = default)
    {
        if (standingsStore is InMemoryLeagueStandingsStore memStandings)
        {
            memStandings.SetMatchVoided(leagueId, roomCode, isVoided, reason, isVoided ? DateTimeOffset.UtcNow : null);
            return Task.FromResult(true);
        }

        return Task.FromResult(false);
    }

    public Task<IReadOnlyList<SeasonChampionDto>> ListDefendingChampionsAsync(Guid leagueId, CancellationToken cancellationToken = default)
    {
        SeasonChampionDto[] latest = _champions.Values
            .Where(c => c.LeagueId == leagueId)
            .GroupBy(c => c.SeasonNumber)
            .OrderByDescending(g => g.Key)
            .FirstOrDefault()
            ?.OrderBy(c => c.EntityName, StringComparer.OrdinalIgnoreCase)
            .ToArray() ?? [];
        return Task.FromResult<IReadOnlyList<SeasonChampionDto>>(latest);
    }

    public Task<IReadOnlyList<ProfileSeasonTrophyDto>> ListProfileTrophiesAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        ProfileSeasonTrophyDto[] list = _champions.Values
            .Where(c => (c.EntityType == LeagueEntityType.Player && c.EntityId == userId) || c.MemberUserIds.Contains(userId))
            .OrderByDescending(c => c.AwardedAtUtc)
            .Select(c => new ProfileSeasonTrophyDto(
                c.SeasonId,
                c.LeagueId,
                string.Empty,
                string.Empty,
                c.SeasonNumber,
                c.SeasonName,
                c.EntityType,
                c.EntityId,
                c.EntityName,
                c.FinalPoints,
                c.AwardedAtUtc))
            .ToArray();
        return Task.FromResult<IReadOnlyList<ProfileSeasonTrophyDto>>(list);
    }

    private IReadOnlyList<LeagueMatchResultFact> GetLeagueFacts(Guid leagueId) =>
        standingsStore is InMemoryLeagueStandingsStore mem ? mem.GetAllForLeague(leagueId) : [];

    private SeasonSummaryDto ToSummary(SeasonRecord s)
    {
        IReadOnlyList<LeagueMatchResultFact> facts = GetLeagueFacts(s.LeagueId);
        int counted = facts
            .Where(f => f.SeasonId == s.SeasonId && f.CountsTowardStandings && !f.IsVoided)
            .Select(f => f.RoomCode)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count();
        int rosterCount = _rosters.Values.Count(r => r.SeasonId == s.SeasonId && r.Status == SeasonRosterStatus.Active);
        SeasonChampionDto[] champs = _champions.Values
            .Where(c => c.SeasonId == s.SeasonId)
            .OrderBy(c => c.EntityName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        return new SeasonSummaryDto(
            s.SeasonId,
            s.LeagueId,
            s.SeasonNumber,
            s.Name,
            s.Status,
            s.Rules,
            s.RulesLockedAtUtc.HasValue,
            s.RulesLockedAtUtc,
            s.StartsAtUtc,
            s.EndsAtUtc,
            s.TargetWeeks,
            s.CreatedAtUtc,
            s.ActivatedAtUtc,
            s.ArchivedAtUtc,
            counted,
            rosterCount,
            champs);
    }

    private sealed class SeasonRecord
    {
        public Guid SeasonId { get; set; }
        public Guid LeagueId { get; set; }
        public int SeasonNumber { get; set; }
        public string Name { get; set; } = string.Empty;
        public SeasonStatus Status { get; set; }
        public SeasonRulesDto Rules { get; set; } = SeasonRulesDto.Default;
        public DateTimeOffset? RulesLockedAtUtc { get; set; }
        public DateTimeOffset? StartsAtUtc { get; set; }
        public DateTimeOffset? EndsAtUtc { get; set; }
        public int? TargetWeeks { get; set; }
        public DateTimeOffset CreatedAtUtc { get; set; }
        public DateTimeOffset? ActivatedAtUtc { get; set; }
        public DateTimeOffset? ArchivedAtUtc { get; set; }
    }
}
