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

public sealed record MissingUserClaim;

public sealed record ProfileStoreUnavailable;

public sealed record ProfileNotFound;

public sealed record ProfileValidationError(string ErrorCode, string Message);

public union ProfileLookupOutcome(
    UserRecord,
    MissingUserClaim,
    ProfileStoreUnavailable,
    ProfileNotFound);

public union ProfileUpdateOutcome(
    UserRecord,
    MissingUserClaim,
    ProfileValidationError,
    ProfileStoreUnavailable,
    ProfileNotFound);

public union PlayerStatsOutcome(
    PlayerStatsRecord,
    MissingUserClaim,
    ProfileStoreUnavailable);

public union GuestClaimOutcome(
    ClaimGuestResult,
    MissingUserClaim,
    ProfileValidationError,
    ProfileStoreUnavailable);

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
    public async Task<IActionResult> GetMeAsync(CancellationToken cancellationToken) =>
        await ExecuteGetMeAsync(cancellationToken) switch
        {
            MissingUserClaim => Unauthorized(),
            ProfileStoreUnavailable => DatabaseUnavailable(),
            ProfileNotFound => NotFound(new { error = "profile_not_found" }),
            UserRecord profile => ToProfileResult(profile)
        };

    [HttpPatch("me")]
    public async Task<IActionResult> UpdateMeAsync(
        [FromBody] UpdateProfileRequest request,
        CancellationToken cancellationToken) =>
        await ExecuteUpdateMeAsync(request, cancellationToken) switch
        {
            MissingUserClaim => Unauthorized(),
            ProfileValidationError err => ValidationFailure(err),
            ProfileStoreUnavailable => DatabaseUnavailable(),
            ProfileNotFound => NotFound(new { error = "profile_not_found" }),
            UserRecord updated => ToProfileResult(updated)
        };

    [HttpGet("me/stats")]
    public async Task<IActionResult> GetMyStatsAsync(CancellationToken cancellationToken) =>
        await ExecuteGetStatsAsync(cancellationToken) switch
        {
            MissingUserClaim => Unauthorized(),
            ProfileStoreUnavailable => DatabaseUnavailable(),
            PlayerStatsRecord stats => Ok(new
            {
                stats.GamesPlayed,
                stats.RoundsSolved,
                stats.TotalPoints,
                stats.AverageSolveTimeMs
            })
        };

    [EnableRateLimiting("claim-guest")]
    [HttpPost("claim-guest")]
    public async Task<IActionResult> ClaimGuestAsync(
        [FromBody] ClaimGuestRequest request,
        CancellationToken cancellationToken) =>
        await ExecuteClaimGuestAsync(request, cancellationToken) switch
        {
            MissingUserClaim => Unauthorized(),
            ProfileValidationError err => ValidationFailure(err),
            ProfileStoreUnavailable => DatabaseUnavailable(),
            ClaimGuestResult result => Ok(new
            {
                result.ClaimedRooms,
                result.ClaimedRoundResults
            })
        };

    private async Task<ProfileLookupOutcome> ExecuteGetMeAsync(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out Guid userId))
        {
            return new MissingUserClaim();
        }

        if (userSync is null)
        {
            return new ProfileStoreUnavailable();
        }

        UserRecord? profile = await userSync.GetUserByIdAsync(userId, cancellationToken);
        return profile is null ? new ProfileNotFound() : profile;
    }

    private async Task<ProfileUpdateOutcome> ExecuteUpdateMeAsync(
        UpdateProfileRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out Guid userId))
        {
            return new MissingUserClaim();
        }

        string trimmedDisplayName = request.DisplayName?.Trim() ?? string.Empty;
        if (trimmedDisplayName.Length is < 1 or > 40)
        {
            return new ProfileValidationError(
                "invalid_display_name",
                "Display name must be between 1 and 40 characters.");
        }

        if (userSync is null)
        {
            return new ProfileStoreUnavailable();
        }

        UserRecord? updated = await userSync.UpdateDisplayNameAsync(userId, trimmedDisplayName, cancellationToken);
        if (updated is null)
        {
            return new ProfileNotFound();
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

        return updated;
    }

    private async Task<PlayerStatsOutcome> ExecuteGetStatsAsync(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out Guid userId))
        {
            return new MissingUserClaim();
        }

        if (userSync is null)
        {
            return new ProfileStoreUnavailable();
        }

        return await userSync.GetPlayerStatsAsync(userId, cancellationToken);
    }

    private async Task<GuestClaimOutcome> ExecuteClaimGuestAsync(
        ClaimGuestRequest request,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out Guid userId))
        {
            return new MissingUserClaim();
        }

        string trimmedSessionId = request.PlayerSessionId?.Trim() ?? string.Empty;
        if (!SecurityGuards.IsValidUuidV4(trimmedSessionId))
        {
            return new ProfileValidationError(
                "invalid_player_session_id",
                "playerSessionId must be a valid canonical UUIDv4.");
        }

        if (userSync is null)
        {
            return new ProfileStoreUnavailable();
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

        return result;
    }

    private bool TryGetUserId(out Guid userId) =>
        Guid.TryParse(User.FindFirstValue(MusicallyClaimTypes.UserId), out userId);

    private BadRequestObjectResult ValidationFailure(ProfileValidationError error) =>
        BadRequest(new { error = error.ErrorCode, message = error.Message });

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
