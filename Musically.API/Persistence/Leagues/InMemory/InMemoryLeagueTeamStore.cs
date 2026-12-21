using System.Collections.Concurrent;
using Musically.API.Contracts;

namespace Musically.API.Persistence.Leagues.InMemory;

public sealed class InMemoryLeagueTeamStore : ILeagueTeamStore
{
    private readonly ConcurrentDictionary<Guid, LeagueTeamDto> _teams = new();

    public Task<IReadOnlyList<LeagueTeamDto>> ListTeamsAsync(
        Guid leagueId,
        Guid? viewerUserId,
        bool viewerIsAdmin,
        CancellationToken cancellationToken = default)
    {
        LeagueTeamDto[] list = _teams.Values
            .Where(t => t.LeagueId == leagueId && !t.IsArchived)
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .Select(t =>
            {
                bool canSeeCode = viewerIsAdmin ||
                                  (viewerUserId.HasValue && (t.CaptainUserId == viewerUserId.Value || t.Members.Any(m => m.UserId == viewerUserId.Value)));
                return canSeeCode ? t : t with { JoinCode = null };
            })
            .ToArray();
        return Task.FromResult<IReadOnlyList<LeagueTeamDto>>(list);
    }

    public Task<LeagueTeamDto> CreateTeamAsync(
        Guid leagueId,
        string name,
        Guid? captainUserId,
        string joinCode,
        bool isSoloEntity = false,
        CancellationToken cancellationToken = default)
    {
        List<LeagueTeamMemberDto> members = [];
        if (captainUserId.HasValue)
        {
            RemoveUserFromLeagueTeams(leagueId, captainUserId.Value);
            members.Add(new LeagueTeamMemberDto(captainUserId.Value, "Captain", LeagueTeamRole.Captain, DateTimeOffset.UtcNow));
        }

        LeagueTeamDto team = new(
            Guid.NewGuid(),
            leagueId,
            name,
            captainUserId,
            joinCode,
            false,
            isSoloEntity,
            DateTimeOffset.UtcNow,
            members);
        _teams[team.TeamId] = team;
        return Task.FromResult(team);
    }

    public Task<TeamJoinResult> JoinTeamByCodeAsync(
        Guid leagueId,
        string joinCode,
        Guid userId,
        int maxTeamSize,
        RosterTransferPolicy transferPolicy,
        CancellationToken cancellationToken = default)
    {
        LeagueTeamDto? target = _teams.Values.FirstOrDefault(t =>
            t.LeagueId == leagueId && !t.IsArchived && string.Equals(t.JoinCode, joinCode.Trim(), StringComparison.OrdinalIgnoreCase));
        if (target is null)
        {
            return Task.FromResult(new TeamJoinResult(TeamJoinStatus.TeamNotFound));
        }

        if (target.Members.Any(m => m.UserId == userId))
        {
            return Task.FromResult(new TeamJoinResult(TeamJoinStatus.AlreadyOnTeam));
        }

        bool onAnotherTeam = _teams.Values.Any(t => t.LeagueId == leagueId && t.TeamId != target.TeamId && t.Members.Any(m => m.UserId == userId));
        if (onAnotherTeam && transferPolicy == RosterTransferPolicy.AdminApprovalRequired)
        {
            return Task.FromResult(new TeamJoinResult(TeamJoinStatus.TransferRequiresApproval));
        }

        if (target.Members.Count >= maxTeamSize)
        {
            return Task.FromResult(new TeamJoinResult(TeamJoinStatus.TeamFull));
        }

        RemoveUserFromLeagueTeams(leagueId, userId);
        List<LeagueTeamMemberDto> updatedMembers = [.. target.Members, new LeagueTeamMemberDto(userId, "Member", LeagueTeamRole.Member, DateTimeOffset.UtcNow)];
        LeagueTeamDto updated = target with { Members = updatedMembers };
        _teams[target.TeamId] = updated;
        return Task.FromResult(new TeamJoinResult(TeamJoinStatus.Joined, updated));
    }

    public Task<TeamJoinStatus> AddMemberAsync(
        Guid leagueId,
        Guid teamId,
        Guid userId,
        LeagueTeamRole role,
        int maxTeamSize,
        CancellationToken cancellationToken = default)
    {
        if (!_teams.TryGetValue(teamId, out LeagueTeamDto? target) || target.LeagueId != leagueId)
        {
            return Task.FromResult(TeamJoinStatus.TeamNotFound);
        }

        if (target.IsArchived)
        {
            return Task.FromResult(TeamJoinStatus.TeamArchived);
        }

        if (target.Members.Any(m => m.UserId == userId))
        {
            return Task.FromResult(TeamJoinStatus.AlreadyOnTeam);
        }

        if (target.Members.Count >= maxTeamSize)
        {
            return Task.FromResult(TeamJoinStatus.TeamFull);
        }

        RemoveUserFromLeagueTeams(leagueId, userId);
        List<LeagueTeamMemberDto> updatedMembers = [.. target.Members, new LeagueTeamMemberDto(userId, "Member", role, DateTimeOffset.UtcNow)];
        _teams[teamId] = target with { Members = updatedMembers, CaptainUserId = role == LeagueTeamRole.Captain ? userId : target.CaptainUserId };
        return Task.FromResult(TeamJoinStatus.Joined);
    }

    public Task<TeamLeaveResult> LeaveTeamAsync(
        Guid leagueId,
        Guid teamId,
        Guid userId,
        bool confirmArchive,
        CancellationToken cancellationToken = default)
    {
        if (!_teams.TryGetValue(teamId, out LeagueTeamDto? target) || target.LeagueId != leagueId)
        {
            return Task.FromResult(new TeamLeaveResult(TeamLeaveStatus.TeamNotFound));
        }

        if (target.Members.All(m => m.UserId != userId))
        {
            return Task.FromResult(new TeamLeaveResult(TeamLeaveStatus.NotAMember));
        }

        if (target.Members.Count <= 1 && !confirmArchive)
        {
            return Task.FromResult(new TeamLeaveResult(TeamLeaveStatus.ArchiveConfirmationRequired));
        }

        List<LeagueTeamMemberDto> remaining = target.Members.Where(m => m.UserId != userId).ToList();
        bool archived = remaining.Count == 0;
        _teams[teamId] = target with
        {
            Members = remaining,
            IsArchived = archived,
            CaptainUserId = archived ? null : remaining[0].UserId
        };
        return Task.FromResult(new TeamLeaveResult(TeamLeaveStatus.Left, archived));
    }

    public Task<bool> SetTeamArchivedAsync(Guid leagueId, Guid teamId, bool isArchived, CancellationToken cancellationToken = default)
    {
        if (!_teams.TryGetValue(teamId, out LeagueTeamDto? target) || target.LeagueId != leagueId)
        {
            return Task.FromResult(false);
        }

        _teams[teamId] = target with { IsArchived = isArchived };
        return Task.FromResult(true);
    }

    public Task<bool> TransferCaptainAsync(Guid leagueId, Guid teamId, Guid newCaptainUserId, CancellationToken cancellationToken = default)
    {
        if (!_teams.TryGetValue(teamId, out LeagueTeamDto? target) || target.LeagueId != leagueId)
        {
            return Task.FromResult(false);
        }

        if (target.Members.All(m => m.UserId != newCaptainUserId))
        {
            return Task.FromResult(false);
        }

        LeagueTeamMemberDto[] updated = target.Members
            .Select(m => m with { Role = m.UserId == newCaptainUserId ? LeagueTeamRole.Captain : LeagueTeamRole.Member })
            .ToArray();
        _teams[teamId] = target with { CaptainUserId = newCaptainUserId, Members = updated };
        return Task.FromResult(true);
    }

    public Task<LeagueTeamDto?> GetActiveTeamForUserAsync(Guid leagueId, Guid userId, CancellationToken cancellationToken = default) =>
        Task.FromResult(_teams.Values.FirstOrDefault(t => t.LeagueId == leagueId && !t.IsArchived && t.Members.Any(m => m.UserId == userId)));

    private void RemoveUserFromLeagueTeams(Guid leagueId, Guid userId)
    {
        foreach (KeyValuePair<Guid, LeagueTeamDto> kvp in _teams)
        {
            if (kvp.Value.LeagueId == leagueId && kvp.Value.Members.Any(m => m.UserId == userId))
            {
                _teams[kvp.Key] = kvp.Value with { Members = kvp.Value.Members.Where(m => m.UserId != userId).ToArray() };
            }
        }
    }
}
