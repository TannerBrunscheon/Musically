using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Leagues;
using Musically.API.Persistence.Leagues;
using Npgsql;

namespace Musically.API.Controllers;

public sealed record LeagueMissingUserClaim;
public sealed record LeagueNotFound;
public sealed record LeagueForbidden(string Message = "League Admin access is required.");
public sealed record LeagueValidationError(string ErrorCode, string Message);
public sealed record LeagueSlugConflict(string Message);
public sealed record LeagueInviteError(int StatusCode, string ErrorCode, string Message);

public union LeagueDetailOutcome(
    LeagueDetailDto,
    LeagueMissingUserClaim,
    LeagueNotFound,
    LeagueForbidden,
    LeagueValidationError,
    LeagueSlugConflict);

public union LeagueMembersOutcome(
    IReadOnlyList<LeagueMemberDto>,
    LeagueMissingUserClaim,
    LeagueNotFound,
    LeagueForbidden);

public union LeagueLookupOutcome(
    LeagueHostLookupDto,
    LeagueMissingUserClaim,
    LeagueNotFound,
    LeagueForbidden,
    LeagueValidationError);

public union LeagueInvitesOutcome(
    IReadOnlyList<LeagueHostInviteDto>,
    LeagueMissingUserClaim,
    LeagueNotFound,
    LeagueForbidden);

public union LeagueInviteCreateOutcome(
    CreatedLeagueHostInviteDto,
    LeagueMissingUserClaim,
    LeagueNotFound,
    LeagueForbidden);

public union LeagueInviteAcceptOutcome(
    InviteAcceptResult,
    LeagueMissingUserClaim,
    LeagueValidationError,
    LeagueInviteError);

/// <summary>
/// Weekly Leagues management, default Game Rules, and multi-Host invite endpoints (#67).
/// </summary>
[ApiController]
[Authorize]
[Route("api/leagues")]
public sealed class LeaguesController(
    ILeagueStore leagueStore,
    ILeagueInviteStore inviteStore,
    ILeagueStandingsStore standingsStore) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> ListMyLeaguesAsync(CancellationToken cancellationToken)
    {
        if (GetUserId() is not { } userId)
        {
            return Unauthorized();
        }

        IReadOnlyList<LeagueSummaryDto> leagues = await leagueStore.ListForUserAsync(userId, cancellationToken);
        return Ok(leagues);
    }

    [AllowAnonymous]
    [HttpGet("{slug}")]
    public async Task<IActionResult> GetBySlugAsync(string slug, CancellationToken cancellationToken)
    {
        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, GetUserId(), cancellationToken);
        return league is null
            ? NotFound(new { error = "league_not_found", message = "League not found." })
            : Ok(league);
    }

    [AllowAnonymous]
    [HttpGet("{slug}/matches")]
    public async Task<IActionResult> ListRecentMatchesAsync(string slug, CancellationToken cancellationToken)
    {
        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, GetUserId(), cancellationToken);
        if (league is null)
        {
            return NotFound(new { error = "league_not_found", message = "League not found." });
        }

        IReadOnlyList<LeagueRecentMatchDto> matches = await standingsStore.ListRecentMatchesAsync(league.LeagueId, 20, cancellationToken);
        return Ok(matches);
    }

    [AllowAnonymous]
    [HttpGet("{slug}/standings")]
    public async Task<IActionResult> GetStandingsAsync(string slug, CancellationToken cancellationToken)
    {
        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, GetUserId(), cancellationToken);
        if (league is null)
        {
            return NotFound(new { error = "league_not_found", message = "League not found." });
        }

        LeagueStandingsResponseDto standings = await standingsStore.GetStandingsAsync(league, cancellationToken);
        return Ok(standings);
    }

    [HttpPost]
    public async Task<IActionResult> CreateLeagueAsync(
        [FromBody] CreateLeagueRequest request,
        CancellationToken cancellationToken) =>
        await ExecuteCreateLeagueAsync(request, cancellationToken) switch
        {
            LeagueMissingUserClaim => Unauthorized(),
            LeagueValidationError err => BadRequest(new { error = err.ErrorCode, message = err.Message }),
            LeagueSlugConflict conflict => Conflict(new { error = "slug_taken", message = conflict.Message }),
            LeagueDetailDto created => Created($"/api/leagues/{created.Slug}", created),
            _ => StatusCode(StatusCodes.Status500InternalServerError)
        };

    [HttpPatch("{slug}/settings")]
    public async Task<IActionResult> UpdateSettingsAsync(
        string slug,
        [FromBody] UpdateLeagueSettingsRequest request,
        CancellationToken cancellationToken) =>
        await ExecuteUpdateSettingsAsync(slug, request, cancellationToken) switch
        {
            LeagueMissingUserClaim => Unauthorized(),
            LeagueNotFound => NotFound(new { error = "league_not_found" }),
            LeagueForbidden f => StatusCode(StatusCodes.Status403Forbidden, new { error = "forbidden", message = f.Message }),
            LeagueValidationError err => BadRequest(new { error = err.ErrorCode, message = err.Message }),
            LeagueDetailDto updated => Ok(updated),
            _ => StatusCode(StatusCodes.Status500InternalServerError)
        };

    [HttpPut("{slug}/default-rules")]
    public async Task<IActionResult> UpdateDefaultRulesAsync(
        string slug,
        [FromBody] UpdateLeagueDefaultRulesRequest request,
        CancellationToken cancellationToken) =>
        await ExecuteUpdateDefaultRulesAsync(slug, request, cancellationToken) switch
        {
            LeagueMissingUserClaim => Unauthorized(),
            LeagueNotFound => NotFound(new { error = "league_not_found" }),
            LeagueForbidden f => StatusCode(StatusCodes.Status403Forbidden, new { error = "forbidden", message = f.Message }),
            LeagueValidationError err => BadRequest(new { error = err.ErrorCode, message = err.Message }),
            LeagueDetailDto updated => Ok(updated),
            _ => StatusCode(StatusCodes.Status500InternalServerError)
        };

    [HttpGet("{slug}/members")]
    public async Task<IActionResult> ListMembersAsync(string slug, CancellationToken cancellationToken) =>
        await ExecuteListMembersAsync(slug, cancellationToken) switch
        {
            LeagueMissingUserClaim => Unauthorized(),
            LeagueNotFound => NotFound(new { error = "league_not_found" }),
            LeagueForbidden f => StatusCode(StatusCodes.Status403Forbidden, new { error = "forbidden", message = f.Message }),
            IReadOnlyList<LeagueMemberDto> members => Ok(members)
        };

    [EnableRateLimiting("league-lookup")]
    [HttpGet("{slug}/members/lookup")]
    public async Task<IActionResult> LookupUserAsync(
        string slug,
        [FromQuery] string? q,
        CancellationToken cancellationToken) =>
        await ExecuteLookupAsync(slug, q, cancellationToken) switch
        {
            LeagueMissingUserClaim => Unauthorized(),
            LeagueNotFound => NotFound(new { error = "user_or_league_not_found" }),
            LeagueForbidden f => StatusCode(StatusCodes.Status403Forbidden, new { error = "forbidden", message = f.Message }),
            LeagueValidationError err => BadRequest(new { error = err.ErrorCode, message = err.Message }),
            LeagueHostLookupDto match => Ok(match)
        };

    [HttpPost("{slug}/members")]
    public async Task<IActionResult> ConnectHostAsync(
        string slug,
        [FromBody] ConnectLeagueHostRequest request,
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

        await leagueStore.ConnectHostMemberAsync(league.LeagueId, request.UserId, cancellationToken);
        IReadOnlyList<LeagueMemberDto> members = await leagueStore.ListMembersAsync(league.LeagueId, cancellationToken);
        return Ok(members);
    }

    [HttpDelete("{slug}/members/{targetUserId:guid}")]
    public async Task<IActionResult> RemoveHostAsync(
        string slug,
        Guid targetUserId,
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

        bool removed = await leagueStore.RemoveHostMemberAsync(league.LeagueId, targetUserId, cancellationToken);
        return removed
            ? NoContent()
            : BadRequest(new { error = "cannot_remove_member", message = "Cannot remove the league owner or unknown member." });
    }

    [HttpGet("{slug}/invites")]
    public async Task<IActionResult> ListInvitesAsync(string slug, CancellationToken cancellationToken) =>
        await ExecuteListInvitesAsync(slug, cancellationToken) switch
        {
            LeagueMissingUserClaim => Unauthorized(),
            LeagueNotFound => NotFound(new { error = "league_not_found" }),
            LeagueForbidden f => StatusCode(StatusCodes.Status403Forbidden, new { error = "forbidden", message = f.Message }),
            IReadOnlyList<LeagueHostInviteDto> invites => Ok(invites)
        };

    [HttpPost("{slug}/invites")]
    public async Task<IActionResult> CreateInviteAsync(
        string slug,
        [FromBody] CreateLeagueHostInviteRequest request,
        CancellationToken cancellationToken) =>
        await ExecuteCreateInviteAsync(slug, request, cancellationToken) switch
        {
            LeagueMissingUserClaim => Unauthorized(),
            LeagueNotFound => NotFound(new { error = "league_not_found" }),
            LeagueForbidden f => StatusCode(StatusCodes.Status403Forbidden, new { error = "forbidden", message = f.Message }),
            CreatedLeagueHostInviteDto created => Ok(created)
        };

    [HttpDelete("{slug}/invites/{inviteId:guid}")]
    public async Task<IActionResult> RevokeInviteAsync(
        string slug,
        Guid inviteId,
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

        bool revoked = await inviteStore.RevokeInviteAsync(league.LeagueId, inviteId, cancellationToken);
        return revoked ? NoContent() : NotFound(new { error = "invite_not_found" });
    }

    [HttpPost("invites/accept")]
    public async Task<IActionResult> AcceptInviteAsync(
        [FromBody] AcceptLeagueHostInviteRequest request,
        CancellationToken cancellationToken) =>
        await ExecuteAcceptInviteAsync(request, cancellationToken) switch
        {
            LeagueMissingUserClaim => Unauthorized(),
            LeagueValidationError err => BadRequest(new { error = err.ErrorCode, message = err.Message }),
            LeagueInviteError err => StatusCode(err.StatusCode, new { error = err.ErrorCode, message = err.Message }),
            InviteAcceptResult accepted => Ok(new { leagueSlug = accepted.LeagueSlug, leagueId = accepted.LeagueId })
        };

    private async Task<LeagueDetailOutcome> ExecuteCreateLeagueAsync(CreateLeagueRequest request, CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueMissingUserClaim();
        }

        string name = LeagueSettingsNormalizer.NormalizeName(request.Name);
        if (string.IsNullOrWhiteSpace(name))
        {
            return new LeagueValidationError("invalid_name", "League name is required.");
        }

        string slug = LeagueSettingsNormalizer.NormalizeSlug(request.Slug, name);
        LeagueSettingsDto settings = LeagueSettingsNormalizer.Normalize(request.Settings);
        RoomOptionsDto rules = RoomOptionsNormalizer.NormalizeOptions(request.DefaultRules ?? new RoomOptionsDto());

        try
        {
            return await leagueStore.CreateLeagueAsync(userId, name, slug, settings, rules, ct);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return new LeagueSlugConflict($"Slug '{slug}' is already in use.");
        }
        catch (InvalidOperationException ex)
        {
            return new LeagueSlugConflict(ex.Message);
        }
    }

    private async Task<LeagueDetailOutcome> ExecuteUpdateSettingsAsync(
        string slug,
        UpdateLeagueSettingsRequest request,
        CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueMissingUserClaim();
        }

        LeagueDetailDto? existing = await leagueStore.GetBySlugAsync(slug, userId, ct);
        if (existing is null)
        {
            return new LeagueNotFound();
        }

        if (existing.CurrentUserRole != LeagueMemberRole.Admin)
        {
            return new LeagueForbidden();
        }

        string? normalizedName = request.Name is not null ? LeagueSettingsNormalizer.NormalizeName(request.Name) : null;
        if (normalizedName is not null && string.IsNullOrWhiteSpace(normalizedName))
        {
            return new LeagueValidationError("invalid_name", "League name cannot be empty.");
        }

        LeagueSettingsDto settings = LeagueSettingsNormalizer.Normalize(request.Settings ?? existing.Settings);
        LeagueDetailDto? updated = await leagueStore.UpdateSettingsAsync(existing.LeagueId, normalizedName, settings, userId, ct);
        return updated is null ? new LeagueNotFound() : updated;
    }

    private async Task<LeagueDetailOutcome> ExecuteUpdateDefaultRulesAsync(
        string slug,
        UpdateLeagueDefaultRulesRequest request,
        CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueMissingUserClaim();
        }

        LeagueDetailDto? existing = await leagueStore.GetBySlugAsync(slug, userId, ct);
        if (existing is null)
        {
            return new LeagueNotFound();
        }

        if (existing.CurrentUserRole != LeagueMemberRole.Admin)
        {
            return new LeagueForbidden();
        }

        if (request.DefaultRules is null)
        {
            return new LeagueValidationError("invalid_rules", "Default rules payload is required.");
        }

        LeagueDetailDto? updated = await leagueStore.UpdateDefaultRulesAsync(existing.LeagueId, request.DefaultRules, userId, ct);
        return updated is null ? new LeagueNotFound() : updated;
    }

    private async Task<LeagueMembersOutcome> ExecuteListMembersAsync(string slug, CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueMissingUserClaim();
        }

        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, userId, ct);
        if (league is null)
        {
            return new LeagueNotFound();
        }

        if (league.CurrentUserRole is null)
        {
            return new LeagueForbidden("League host or admin membership is required.");
        }

        IReadOnlyList<LeagueMemberDto> members = await leagueStore.ListMembersAsync(league.LeagueId, ct);
        return new LeagueMembersOutcome(members);
    }

    private async Task<LeagueLookupOutcome> ExecuteLookupAsync(string slug, string? query, CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueMissingUserClaim();
        }

        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, userId, ct);
        if (league is null)
        {
            return new LeagueNotFound();
        }

        if (league.CurrentUserRole != LeagueMemberRole.Admin)
        {
            return new LeagueForbidden();
        }

        string trimmed = (query ?? string.Empty).Trim();
        if (trimmed.Length < 2)
        {
            return new LeagueValidationError("invalid_query", "Enter an exact username or email address.");
        }

        LeagueHostLookupDto? match = await leagueStore.LookupUserExactAsync(trimmed, ct);
        return match is null ? new LeagueNotFound() : match;
    }

    private async Task<LeagueInvitesOutcome> ExecuteListInvitesAsync(string slug, CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueMissingUserClaim();
        }

        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, userId, ct);
        if (league is null)
        {
            return new LeagueNotFound();
        }

        if (league.CurrentUserRole != LeagueMemberRole.Admin)
        {
            return new LeagueForbidden();
        }

        IReadOnlyList<LeagueHostInviteDto> invites = await inviteStore.ListInvitesAsync(league.LeagueId, ct);
        return new LeagueInvitesOutcome(invites);
    }

    private async Task<LeagueInviteCreateOutcome> ExecuteCreateInviteAsync(
        string slug,
        CreateLeagueHostInviteRequest request,
        CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueMissingUserClaim();
        }

        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, userId, ct);
        if (league is null)
        {
            return new LeagueNotFound();
        }

        if (league.CurrentUserRole != LeagueMemberRole.Admin)
        {
            return new LeagueForbidden();
        }

        string rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        string tokenHash = HashToken(rawToken);
        int days = Math.Clamp(request.ExpiresInDays <= 0 ? 7 : request.ExpiresInDays, 1, 30);
        string? email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();

        LeagueHostInviteDto invite = await inviteStore.CreateInviteAsync(
            league.LeagueId,
            tokenHash,
            email,
            userId,
            DateTimeOffset.UtcNow.AddDays(days),
            ct);
        return new CreatedLeagueHostInviteDto(invite, rawToken);
    }

    private async Task<LeagueInviteAcceptOutcome> ExecuteAcceptInviteAsync(
        AcceptLeagueHostInviteRequest request,
        CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueMissingUserClaim();
        }

        string token = (request.Token ?? string.Empty).Trim();
        if (token.Length < 16)
        {
            return new LeagueValidationError("invalid_token", "Invite token is missing or invalid.");
        }

        InviteAcceptResult result = await inviteStore.AcceptInviteAsync(HashToken(token), userId, ct);
        return result.Status switch
        {
            InviteAcceptStatus.Accepted => result,
            InviteAcceptStatus.NotFound => new LeagueInviteError(StatusCodes.Status404NotFound, "invite_not_found", "Invite link not found."),
            InviteAcceptStatus.Revoked => new LeagueInviteError(StatusCodes.Status410Gone, "invite_revoked", "This invite link has been revoked."),
            InviteAcceptStatus.AlreadyUsed => new LeagueInviteError(StatusCodes.Status409Conflict, "invite_used", "This invite link has already been used."),
            InviteAcceptStatus.Expired => new LeagueInviteError(StatusCodes.Status410Gone, "invite_expired", "This invite link has expired."),
            _ => new LeagueInviteError(StatusCodes.Status400BadRequest, "invite_invalid", "Invite link cannot be accepted.")
        };
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private Guid? GetUserId()
    {
        string? raw = User.FindFirstValue(MusicallyClaimTypes.UserId);
        return Guid.TryParse(raw, out Guid id) ? id : null;
    }
}
