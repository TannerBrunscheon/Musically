using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Persistence.Leagues;

namespace Musically.API.Controllers;

/// <summary>
/// Optional Season Management, Season Rules, roster registration, archive, and match void/restore endpoints (#122).
/// </summary>
[ApiController]
[Authorize]
[Route("api/leagues/{slug}/seasons")]
public sealed class SeasonsController(
    ILeagueStore leagueStore,
    ISeasonStore seasonStore,
    ILeagueTeamStore teamStore) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("overview")]
    public async Task<IActionResult> GetOverviewAsync(string slug, CancellationToken cancellationToken)
    {
        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, GetUserId(), cancellationToken);
        if (league is null)
        {
            return NotFound(new { error = "league_not_found", message = "League not found." });
        }

        SeasonRulesDto defaultRules = await seasonStore.GetDefaultSeasonRulesAsync(league.LeagueId, cancellationToken);
        IReadOnlyList<SeasonSummaryDto> seasons = await seasonStore.ListSeasonsAsync(league.LeagueId, cancellationToken);
        SeasonSummaryDto? openSeason = seasons.FirstOrDefault(s => s.Status != SeasonStatus.Archived);
        SeasonDetailDto? openDetail = openSeason is not null
            ? await seasonStore.GetSeasonDetailAsync(league, openSeason.SeasonId, cancellationToken)
            : null;
        IReadOnlyList<SeasonChampionDto> defendingChampions = await seasonStore.ListDefendingChampionsAsync(league.LeagueId, cancellationToken);

        return Ok(new
        {
            seasonsEnabled = league.Settings.SeasonsEnabled,
            defaultSeasonRules = defaultRules,
            openSeason = openDetail,
            seasons,
            defendingChampions
        });
    }

    [AllowAnonymous]
    [HttpGet]
    public async Task<IActionResult> ListSeasonsAsync(string slug, CancellationToken cancellationToken)
    {
        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, GetUserId(), cancellationToken);
        if (league is null)
        {
            return NotFound(new { error = "league_not_found", message = "League not found." });
        }

        IReadOnlyList<SeasonSummaryDto> seasons = await seasonStore.ListSeasonsAsync(league.LeagueId, cancellationToken);
        return Ok(seasons);
    }

    [AllowAnonymous]
    [HttpGet("{seasonId:guid}")]
    public async Task<IActionResult> GetSeasonDetailAsync(
        string slug,
        Guid seasonId,
        CancellationToken cancellationToken)
    {
        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, GetUserId(), cancellationToken);
        if (league is null)
        {
            return NotFound(new { error = "league_not_found", message = "League not found." });
        }

        SeasonDetailDto? detail = await seasonStore.GetSeasonDetailAsync(league, seasonId, cancellationToken);
        return detail is null
            ? NotFound(new { error = "season_not_found", message = "Season not found." })
            : Ok(detail);
    }

    [HttpPut("default-rules")]
    public async Task<IActionResult> UpdateDefaultSeasonRulesAsync(
        string slug,
        [FromBody] UpdateLeagueDefaultSeasonRulesRequest request,
        CancellationToken cancellationToken)
    {
        (LeagueDetailDto? league, IActionResult? error) = await RequireAdminAsync(slug, cancellationToken);
        if (error is not null || league is null)
        {
            return error!;
        }

        if (request.DefaultSeasonRules is null)
        {
            return BadRequest(new { error = "invalid_rules", message = "Default season rules payload is required." });
        }

        SeasonRulesDto saved = await seasonStore.UpdateDefaultSeasonRulesAsync(
            league.LeagueId,
            request.DefaultSeasonRules,
            cancellationToken);
        return Ok(saved);
    }

    [HttpPost]
    public async Task<IActionResult> CreateSeasonAsync(
        string slug,
        [FromBody] CreateSeasonRequest request,
        CancellationToken cancellationToken)
    {
        (LeagueDetailDto? league, IActionResult? error) = await RequireAdminAsync(slug, cancellationToken);
        if (error is not null || league is null)
        {
            return error!;
        }

        SeasonCreateResult result = await seasonStore.CreateSeasonAsync(league, request, cancellationToken);
        if (!result.Succeeded || result.Season is null)
        {
            return Conflict(new { error = result.ErrorCode ?? "create_failed", message = result.ErrorMessage });
        }

        SeasonDetailDto? detail = await seasonStore.GetSeasonDetailAsync(league, result.Season.SeasonId, cancellationToken);
        return Created($"/api/leagues/{slug}/seasons/{result.Season.SeasonId}", detail ?? (object)result.Season);
    }

    [HttpPatch("{seasonId:guid}/rules")]
    public async Task<IActionResult> UpdateSeasonRulesAsync(
        string slug,
        Guid seasonId,
        [FromBody] UpdateSeasonRulesRequest request,
        CancellationToken cancellationToken)
    {
        (LeagueDetailDto? league, IActionResult? error) = await RequireAdminAsync(slug, cancellationToken);
        if (error is not null || league is null)
        {
            return error!;
        }

        SeasonMutationResult result = await seasonStore.UpdateSeasonRulesAsync(league.LeagueId, seasonId, request, cancellationToken);
        if (!result.Succeeded)
        {
            int status = result.ErrorCode == "season_not_found" ? StatusCodes.Status404NotFound : StatusCodes.Status409Conflict;
            return StatusCode(status, new { error = result.ErrorCode, message = result.ErrorMessage });
        }

        return Ok(result.Season);
    }

    [HttpPost("{seasonId:guid}/activate")]
    public async Task<IActionResult> ActivateSeasonAsync(
        string slug,
        Guid seasonId,
        CancellationToken cancellationToken)
    {
        (LeagueDetailDto? league, IActionResult? error) = await RequireAdminAsync(slug, cancellationToken);
        if (error is not null || league is null)
        {
            return error!;
        }

        SeasonMutationResult result = await seasonStore.ActivateSeasonAsync(league.LeagueId, seasonId, cancellationToken);
        if (!result.Succeeded)
        {
            return Conflict(new { error = result.ErrorCode, message = result.ErrorMessage });
        }

        return Ok(result.Season);
    }

    [HttpPost("{seasonId:guid}/archive")]
    public async Task<IActionResult> ArchiveSeasonAsync(
        string slug,
        Guid seasonId,
        CancellationToken cancellationToken)
    {
        (LeagueDetailDto? league, IActionResult? error) = await RequireAdminAsync(slug, cancellationToken);
        if (error is not null || league is null)
        {
            return error!;
        }

        SeasonMutationResult result = await seasonStore.ArchiveSeasonAsync(league, seasonId, cancellationToken);
        if (!result.Succeeded)
        {
            int status = result.ErrorCode == "season_not_found" ? StatusCodes.Status404NotFound : StatusCodes.Status409Conflict;
            return StatusCode(status, new { error = result.ErrorCode, message = result.ErrorMessage });
        }

        return Ok(result.Season);
    }

    [HttpPost("{seasonId:guid}/register")]
    public async Task<IActionResult> RegisterRosterAsync(
        string slug,
        Guid seasonId,
        [FromBody] RegisterSeasonRosterRequest? request,
        CancellationToken cancellationToken)
    {
        if (GetUserId() is not { } userId)
        {
            return Unauthorized();
        }

        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, userId, cancellationToken);
        if (league is null)
        {
            return NotFound(new { error = "league_not_found", message = "League not found." });
        }

        bool ok;
        if (league.Settings.CompetitionFormat == CompetitionFormat.Teams)
        {
            if (request?.TeamId is not { } teamId || teamId == Guid.Empty)
            {
                return BadRequest(new { error = "team_id_required", message = "Select a team to register for this season." });
            }

            bool isAdmin = league.CurrentUserRole == LeagueMemberRole.Admin;
            IReadOnlyList<LeagueTeamDto> teams = await teamStore.ListTeamsAsync(league.LeagueId, userId, isAdmin, cancellationToken);
            LeagueTeamDto? team = teams.FirstOrDefault(t => t.TeamId == teamId && !t.IsArchived);
            if (team is null)
            {
                return NotFound(new { error = "team_not_found", message = "Active team not found." });
            }

            bool isMember = team.Members.Any(m => m.UserId == userId);
            if (!isAdmin && !isMember)
            {
                return StatusCode(StatusCodes.Status403Forbidden, new { error = "forbidden", message = "Only a team member or League Admin can register this team." });
            }

            ok = await seasonStore.RegisterRosterEntityAsync(
                league,
                seasonId,
                LeagueEntityType.Team,
                team.TeamId,
                team.Name,
                team.IsSoloEntity,
                team.Members.Select(m => new SeasonRosterMemberDto(m.UserId, m.DisplayName, m.Role, m.JoinedAtUtc)).ToArray(),
                cancellationToken);
        }
        else
        {
            string displayName = User.FindFirstValue(MusicallyClaimTypes.DisplayName)
                ?? User.Identity?.Name
                ?? "Player";

            ok = await seasonStore.RegisterRosterEntityAsync(
                league,
                seasonId,
                LeagueEntityType.Player,
                userId,
                displayName,
                isSoloEntity: true,
                [],
                cancellationToken);
        }

        return ok
            ? Ok(new { registered = true })
            : Conflict(new { error = "registration_closed", message = "Season is archived or does not exist." });
    }

    [HttpPost("/api/leagues/{slug}/matches/{roomCode}/void")]
    public async Task<IActionResult> VoidMatchAsync(
        string slug,
        string roomCode,
        [FromBody] VoidLeagueMatchRequest? request,
        CancellationToken cancellationToken)
    {
        (LeagueDetailDto? league, IActionResult? error) = await RequireAdminAsync(slug, cancellationToken);
        if (error is not null || league is null)
        {
            return error!;
        }

        Guid actorId = GetUserId()!.Value;
        bool updated = await seasonStore.SetMatchVoidedAsync(
            league.LeagueId,
            roomCode,
            isVoided: true,
            request?.Reason,
            actorId,
            cancellationToken);

        return updated
            ? Ok(new { roomCode = roomCode.ToUpperInvariant(), isVoided = true })
            : NotFound(new { error = "match_not_found", message = "League match not found." });
    }

    [HttpPost("/api/leagues/{slug}/matches/{roomCode}/restore")]
    public async Task<IActionResult> RestoreMatchAsync(
        string slug,
        string roomCode,
        CancellationToken cancellationToken)
    {
        (LeagueDetailDto? league, IActionResult? error) = await RequireAdminAsync(slug, cancellationToken);
        if (error is not null || league is null)
        {
            return error!;
        }

        Guid actorId = GetUserId()!.Value;
        bool updated = await seasonStore.SetMatchVoidedAsync(
            league.LeagueId,
            roomCode,
            isVoided: false,
            reason: null,
            actorId,
            cancellationToken);

        return updated
            ? Ok(new { roomCode = roomCode.ToUpperInvariant(), isVoided = false })
            : NotFound(new { error = "match_not_found", message = "League match not found." });
    }

    private async Task<(LeagueDetailDto? League, IActionResult? Error)> RequireAdminAsync(
        string slug,
        CancellationToken cancellationToken)
    {
        if (GetUserId() is not { } userId)
        {
            return (null, Unauthorized());
        }

        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, userId, cancellationToken);
        if (league is null)
        {
            return (null, NotFound(new { error = "league_not_found", message = "League not found." }));
        }

        if (league.CurrentUserRole != LeagueMemberRole.Admin)
        {
            return (null, StatusCode(StatusCodes.Status403Forbidden, new { error = "forbidden", message = "League Admin access is required." }));
        }

        return (league, null);
    }

    private Guid? GetUserId()
    {
        string? raw = User.FindFirstValue(MusicallyClaimTypes.UserId);
        return Guid.TryParse(raw, out Guid id) ? id : null;
    }
}
