using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Persistence.Leagues;

namespace Musically.API.Controllers;

public sealed record LeagueTeamHttpError(int StatusCode, string ErrorCode, string Message);

public union LeagueTeamCreateOutcome(LeagueTeamDto, LeagueTeamHttpError);
public union LeagueTeamJoinOutcome(LeagueTeamDto, LeagueTeamHttpError);
public union LeagueTeamLeaveOutcome(LeagueLeaveTeamResultDto, LeagueTeamHttpError);

/// <summary>
/// Persistent League Team roster, join-code, policy enforcement, and leave/archive endpoints (#67-s2).
/// </summary>
[ApiController]
[Authorize]
[Route("api/leagues/{slug}/teams")]
public sealed class LeagueTeamsController(
    ILeagueStore leagueStore,
    ILeagueTeamStore teamStore,
    ISeasonStore? seasonStore = null) : ControllerBase
{
    private const string JoinCodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> ListTeamsAsync(string slug, CancellationToken cancellationToken)
    {
        Guid? viewerId = GetUserId();
        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, viewerId, cancellationToken);
        if (league is null)
        {
            return NotFound(new { error = "league_not_found", message = "League not found." });
        }

        bool isAdmin = league.CurrentUserRole == LeagueMemberRole.Admin;
        IReadOnlyList<LeagueTeamDto> teams = await teamStore.ListTeamsAsync(league.LeagueId, viewerId, isAdmin, cancellationToken);
        return Ok(teams);
    }

    [HttpPost]
    public async Task<IActionResult> CreateTeamAsync(
        string slug,
        [FromBody] CreateLeagueTeamRequest request,
        CancellationToken cancellationToken) =>
        await ExecuteCreateAsync(slug, request, cancellationToken) switch
        {
            LeagueTeamHttpError err => StatusCode(err.StatusCode, new { error = err.ErrorCode, message = err.Message }),
            LeagueTeamDto created => Created($"/api/leagues/{slug}/teams", created)
        };

    [HttpPost("join")]
    public async Task<IActionResult> JoinTeamAsync(
        string slug,
        [FromBody] JoinLeagueTeamRequest request,
        CancellationToken cancellationToken) =>
        await ExecuteJoinAsync(slug, request, cancellationToken) switch
        {
            LeagueTeamHttpError err => StatusCode(err.StatusCode, new { error = err.ErrorCode, message = err.Message }),
            LeagueTeamDto joined => Ok(joined)
        };

    [HttpPost("{teamId:guid}/members")]
    public async Task<IActionResult> AddMemberAsync(
        string slug,
        Guid teamId,
        [FromBody] AddLeagueTeamMemberRequest request,
        CancellationToken cancellationToken)
    {
        if (GetUserId() is not { } userId)
        {
            return Unauthorized();
        }

        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, userId, cancellationToken);
        if (league is null)
        {
            return NotFound(new { error = "league_not_found" });
        }

        if (league.CurrentUserRole != LeagueMemberRole.Admin)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "forbidden", message = "League Admin access is required." });
        }

        if (request.UserId == Guid.Empty)
        {
            return BadRequest(new { error = "invalid_user_id", message = "A valid userId is required." });
        }

        TeamJoinStatus status = await teamStore.AddMemberAsync(
            league.LeagueId,
            teamId,
            request.UserId,
            request.Role,
            league.Settings.MaxTeamSize,
            cancellationToken);

        if (status == TeamJoinStatus.Joined && seasonStore is not null)
        {
            await seasonStore.SyncOpenSeasonRosterForTeamAsync(league.LeagueId, teamId, cancellationToken);
        }

        return status switch
        {
            TeamJoinStatus.Joined => Ok(await teamStore.ListTeamsAsync(league.LeagueId, userId, viewerIsAdmin: true, cancellationToken)),
            TeamJoinStatus.TeamNotFound => NotFound(new { error = "team_not_found", message = "Team not found." }),
            TeamJoinStatus.TeamArchived => Conflict(new { error = "team_archived", message = "Cannot add members to an archived team." }),
            TeamJoinStatus.AlreadyOnTeam => Conflict(new { error = "already_on_team", message = "User is already on this team." }),
            TeamJoinStatus.TeamFull => Conflict(new { error = "team_full", message = $"Team is already at max size ({league.Settings.MaxTeamSize})." }),
            _ => BadRequest(new { error = "add_member_failed" })
        };
    }

    [HttpPost("{teamId:guid}/leave")]
    public async Task<IActionResult> LeaveTeamAsync(
        string slug,
        Guid teamId,
        [FromBody] LeaveLeagueTeamRequest? request,
        CancellationToken cancellationToken) =>
        await ExecuteLeaveAsync(slug, teamId, request?.ConfirmArchive ?? false, cancellationToken) switch
        {
            LeagueTeamHttpError err => StatusCode(err.StatusCode, new { error = err.ErrorCode, message = err.Message }),
            LeagueLeaveTeamResultDto result => Ok(result)
        };

    [HttpPost("{teamId:guid}/captain")]
    public async Task<IActionResult> TransferCaptainAsync(
        string slug,
        Guid teamId,
        [FromBody] TransferLeagueTeamCaptainRequest request,
        CancellationToken cancellationToken)
    {
        if (GetUserId() is not { } userId)
        {
            return Unauthorized();
        }

        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, userId, cancellationToken);
        if (league is null)
        {
            return NotFound(new { error = "league_not_found" });
        }

        bool isAdmin = league.CurrentUserRole == LeagueMemberRole.Admin;
        IReadOnlyList<LeagueTeamDto> teams = await teamStore.ListTeamsAsync(league.LeagueId, userId, isAdmin, cancellationToken);
        LeagueTeamDto? team = teams.FirstOrDefault(t => t.TeamId == teamId);
        if (team is null)
        {
            return NotFound(new { error = "team_not_found" });
        }

        if (!isAdmin && team.CaptainUserId != userId)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "forbidden", message = "Only the team Captain or a League Admin can transfer Captain." });
        }

        bool transferred = await teamStore.TransferCaptainAsync(league.LeagueId, teamId, request.UserId, cancellationToken);
        if (!transferred)
        {
            return BadRequest(new { error = "member_not_on_team", message = "Selected user must already be on this team." });
        }

        if (transferred && seasonStore is not null)
        {
            await seasonStore.SyncOpenSeasonRosterForTeamAsync(league.LeagueId, teamId, cancellationToken);
        }

        return Ok(await teamStore.ListTeamsAsync(league.LeagueId, userId, isAdmin, cancellationToken));
    }

    [HttpPost("{teamId:guid}/archive")]
    public async Task<IActionResult> ArchiveTeamAsync(
        string slug,
        Guid teamId,
        [FromQuery] bool archived = true,
        CancellationToken cancellationToken = default)
    {
        if (GetUserId() is not { } userId)
        {
            return Unauthorized();
        }

        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, userId, cancellationToken);
        if (league is null)
        {
            return NotFound(new { error = "league_not_found" });
        }

        if (league.CurrentUserRole != LeagueMemberRole.Admin)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { error = "forbidden", message = "League Admin access is required." });
        }

        bool updated = await teamStore.SetTeamArchivedAsync(league.LeagueId, teamId, archived, cancellationToken);
        if (updated && seasonStore is not null)
        {
            await seasonStore.SyncOpenSeasonRosterForTeamAsync(league.LeagueId, teamId, cancellationToken);
        }
        return updated ? NoContent() : NotFound(new { error = "team_not_found" });
    }

    private async Task<LeagueTeamCreateOutcome> ExecuteCreateAsync(
        string slug,
        CreateLeagueTeamRequest request,
        CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueTeamHttpError(StatusCodes.Status401Unauthorized, "unauthorized", "Sign in required.");
        }

        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, userId, ct);
        if (league is null)
        {
            return new LeagueTeamHttpError(StatusCodes.Status404NotFound, "league_not_found", "League not found.");
        }

        bool isAdmin = league.CurrentUserRole == LeagueMemberRole.Admin;
        if (!isAdmin && league.Settings.TeamRosterPolicy == TeamRosterPolicy.AdminsOnly)
        {
            return new LeagueTeamHttpError(StatusCodes.Status403Forbidden, "roster_admins_only", "Only League Admins can create teams in this league.");
        }

        string trimmedName = (request.Name ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(trimmedName) || trimmedName.Length > 48)
        {
            return new LeagueTeamHttpError(StatusCodes.Status400BadRequest, "invalid_team_name", "Team name must be 1 to 48 characters.");
        }

        Guid? captainId = (!isAdmin || request.JoinAsCaptain) ? userId : null;
        string joinCode = GenerateJoinCode();
        LeagueTeamDto created = await teamStore.CreateTeamAsync(league.LeagueId, trimmedName, captainId, joinCode, isSoloEntity: false, ct);
        if (seasonStore is not null && league.Settings.SeasonsEnabled)
        {
            await seasonStore.SyncOpenSeasonRosterForTeamAsync(league.LeagueId, created.TeamId, ct);
        }
        return created;
    }

    private async Task<LeagueTeamJoinOutcome> ExecuteJoinAsync(
        string slug,
        JoinLeagueTeamRequest request,
        CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueTeamHttpError(StatusCodes.Status401Unauthorized, "unauthorized", "Sign in required.");
        }

        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, userId, ct);
        if (league is null)
        {
            return new LeagueTeamHttpError(StatusCodes.Status404NotFound, "league_not_found", "League not found.");
        }

        string code = (request.JoinCode ?? string.Empty).Trim();
        if (code.Length < 4)
        {
            return new LeagueTeamHttpError(StatusCodes.Status400BadRequest, "invalid_join_code", "Enter a valid team join code.");
        }

        TeamJoinResult result = await teamStore.JoinTeamByCodeAsync(
            league.LeagueId,
            code,
            userId,
            league.Settings.MaxTeamSize,
            league.Settings.RosterTransferPolicy,
            ct);

        if (result.Status == TeamJoinStatus.Joined && result.Team is not null && seasonStore is not null)
        {
            await seasonStore.SyncOpenSeasonRosterForTeamAsync(league.LeagueId, result.Team.TeamId, ct);
        }

        return result.Status switch
        {
            TeamJoinStatus.Joined when result.Team is not null => result.Team,
            TeamJoinStatus.TeamNotFound => new LeagueTeamHttpError(StatusCodes.Status404NotFound, "team_not_found", "No active team found with that join code."),
            TeamJoinStatus.AlreadyOnTeam => new LeagueTeamHttpError(StatusCodes.Status409Conflict, "already_on_team", "You are already on this team."),
            TeamJoinStatus.TeamFull => new LeagueTeamHttpError(StatusCodes.Status409Conflict, "team_full", $"This team is full (max {league.Settings.MaxTeamSize} members)."),
            TeamJoinStatus.TransferRequiresApproval => new LeagueTeamHttpError(StatusCodes.Status403Forbidden, "transfer_requires_admin_approval", "Switching teams requires League Admin approval."),
            _ => new LeagueTeamHttpError(StatusCodes.Status400BadRequest, "join_failed", "Could not join team.")
        };
    }

    private async Task<LeagueTeamLeaveOutcome> ExecuteLeaveAsync(
        string slug,
        Guid teamId,
        bool confirmArchive,
        CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueTeamHttpError(StatusCodes.Status401Unauthorized, "unauthorized", "Sign in required.");
        }

        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, userId, ct);
        if (league is null)
        {
            return new LeagueTeamHttpError(StatusCodes.Status404NotFound, "league_not_found", "League not found.");
        }

        TeamLeaveResult result = await teamStore.LeaveTeamAsync(league.LeagueId, teamId, userId, confirmArchive, ct);
        if (result.Status == TeamLeaveStatus.Left && seasonStore is not null)
        {
            await seasonStore.SyncOpenSeasonRosterForTeamAsync(league.LeagueId, teamId, ct);
        }
        return result.Status switch
        {
            TeamLeaveStatus.Left => new LeagueLeaveTeamResultDto(teamId, result.TeamArchived, false),
            TeamLeaveStatus.ArchiveConfirmationRequired => new LeagueTeamHttpError(
                StatusCodes.Status409Conflict,
                "archive_confirmation_required",
                "You are the last member on this team. Leaving will archive the team (its past points stay preserved)."),
            TeamLeaveStatus.TeamNotFound => new LeagueTeamHttpError(StatusCodes.Status404NotFound, "team_not_found", "Team not found."),
            TeamLeaveStatus.NotAMember => new LeagueTeamHttpError(StatusCodes.Status400BadRequest, "not_a_member", "You are not a member of this team."),
            _ => new LeagueTeamHttpError(StatusCodes.Status400BadRequest, "leave_failed", "Could not leave team.")
        };
    }

    private static string GenerateJoinCode()
    {
        char[] buffer = new char[6];
        for (int i = 0; i < buffer.Length; i++)
        {
            buffer[i] = JoinCodeAlphabet[RandomNumberGenerator.GetInt32(JoinCodeAlphabet.Length)];
        }
        return new string(buffer);
    }

    private Guid? GetUserId()
    {
        string? raw = User.FindFirstValue(MusicallyClaimTypes.UserId);
        return Guid.TryParse(raw, out Guid id) ? id : null;
    }
}
