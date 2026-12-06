using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Musically.API.Auth;
using Musically.API.Game;
using Musically.API.Security;

namespace Musically.API.Controllers;

public sealed record UpdateProfileRequest(string? DisplayName);

public sealed record ClaimGuestRequest(string? PlayerSessionId);

/// <summary>
/// Authenticated user profile, lifetime stats, and guest-history claiming endpoints.
/// </summary>
[ApiController]
[Authorize]
[Route("api/profile")]
public sealed class ProfileController(
    RoomEngineService roomEngine,
    IUserSyncService? userSync = null) : ControllerBase
{
    [HttpGet("me")]
    public async Task<IActionResult> GetMeAsync(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out Guid userId))
        {
            return Unauthorized();
        }

        if (userSync is null)
        {
            return DatabaseUnavailable();
        }

        UserRecord? profile = await userSync.GetUserByIdAsync(userId, cancellationToken);
        return profile is null
            ? NotFound(new { error = "profile_not_found" })
            : ToProfileResult(profile);
    }

    [HttpPatch("me")]
    public async Task<IActionResult> UpdateMeAsync(
        [FromBody] UpdateProfileRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out Guid userId))
        {
            return Unauthorized();
        }

        string trimmedDisplayName = request.DisplayName?.Trim() ?? string.Empty;
        if (trimmedDisplayName.Length is < 1 or > 40)
        {
            return BadRequest(new
            {
                error = "invalid_display_name",
                message = "Display name must be between 1 and 40 characters."
            });
        }

        if (userSync is null)
        {
            return DatabaseUnavailable();
        }

        UserRecord? updated = await userSync.UpdateDisplayNameAsync(userId, trimmedDisplayName, cancellationToken);
        if (updated is null)
        {
            return NotFound(new { error = "profile_not_found" });
        }

        AuthenticateResult cookieAuth = await HttpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (cookieAuth.Succeeded && cookieAuth.Principal is not null)
        {
            ClaimsPrincipal enriched = UserSyncService.EnrichPrincipal(cookieAuth.Principal, updated);
            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                enriched,
                cookieAuth.Properties);
        }

        return ToProfileResult(updated);
    }

    [HttpGet("me/stats")]
    public async Task<IActionResult> GetMyStatsAsync(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out Guid userId))
        {
            return Unauthorized();
        }

        if (userSync is null)
        {
            return DatabaseUnavailable();
        }

        PlayerStatsRecord stats = await userSync.GetPlayerStatsAsync(userId, cancellationToken);
        return Ok(new
        {
            stats.GamesPlayed,
            stats.RoundsSolved,
            stats.TotalPoints,
            stats.AverageSolveTimeMs
        });
    }

    [EnableRateLimiting("claim-guest")]
    [HttpPost("claim-guest")]
    public async Task<IActionResult> ClaimGuestAsync(
        [FromBody] ClaimGuestRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out Guid userId))
        {
            return Unauthorized();
        }

        string trimmedSessionId = request.PlayerSessionId?.Trim() ?? string.Empty;
        if (!SecurityGuards.IsValidUuidV4(trimmedSessionId))
        {
            return BadRequest(new
            {
                error = "invalid_player_session_id",
                message = "playerSessionId must be a valid canonical UUIDv4."
            });
        }

        if (userSync is null)
        {
            return DatabaseUnavailable();
        }

        string normalizedSessionId = trimmedSessionId.ToLowerInvariant();
        ClaimGuestResult result = await userSync.ClaimGuestHistoryAsync(
            userId,
            normalizedSessionId,
            cancellationToken);

        await roomEngine.LinkClaimedPlayerSessionAsync(
            normalizedSessionId,
            userId,
            cancellationToken);

        return Ok(new
        {
            result.ClaimedRooms,
            result.ClaimedRoundResults
        });
    }

    private bool TryGetUserId(out Guid userId) =>
        Guid.TryParse(User.FindFirstValue(MusicallyClaimTypes.UserId), out userId);

    private ObjectResult DatabaseUnavailable() =>
        StatusCode(
            StatusCodes.Status503ServiceUnavailable,
            new { error = "database_unavailable", message = "Profile storage is not configured." });

    private OkObjectResult ToProfileResult(UserRecord profile) =>
        Ok(new
        {
            profile.UserId,
            profile.Email,
            profile.DisplayName,
            profile.AvatarUrl,
            profile.IsAdmin
        });
}
