using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Musically.API.Auth;
using Musically.API.Gateways;
using Musically.API.Persistence.Leagues;
using Musically.API.Security;

namespace Musically.API.Controllers;

public sealed record UpdateProfileRequest(string? DisplayName);

public sealed record ClaimGuestRequest(string? PlayerSessionId, bool AdoptGuestDisplayName = false);

public sealed record MissingUserClaim;

public sealed record ProfileStoreUnavailable;

public sealed record ProfileNotFound;

public sealed record ProfileValidationError(string ErrorCode, string Message);

public sealed record ProfileUsernameConflict(string Message);

public union ProfileLookupOutcome(
    UserRecord,
    MissingUserClaim,
    ProfileStoreUnavailable,
    ProfileNotFound);

public union ProfileUpdateOutcome(
    UserRecord,
    MissingUserClaim,
    ProfileValidationError,
    ProfileUsernameConflict,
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
    RoomMembershipService roomMembership,
    IUserSyncService? userSync = null,
    ISeasonStore? seasonStore = null) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("suggest-username")]
    public async Task<IActionResult> SuggestUsernameAsync(
        [FromQuery] string? roomCode,
        CancellationToken cancellationToken)
    {
        string suggestion = userSync is not null
            ? await userSync.SuggestGuestUsernameAsync(roomCode, cancellationToken)
            : GuestUsernameGenerator.GenerateCandidate();

        return Ok(new { username = suggestion });
    }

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
            ProfileUsernameConflict conflict => Conflict(new { error = "username_taken", message = conflict.Message }),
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
                stats.AverageSolveTimeMs,
                stats.MatchWins,
                stats.FirstPlaceFinishes,
                stats.AvgPointsPerGuessedSong
            })
        };

    [HttpGet("me/trophies")]
    public async Task<IActionResult> GetMyTrophiesAsync(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out Guid userId))
        {
            return Unauthorized();
        }

        if (seasonStore is null)
        {
            return Ok(Array.Empty<object>());
        }

        IReadOnlyList<Contracts.ProfileSeasonTrophyDto> trophies = await seasonStore.ListProfileTrophiesAsync(userId, cancellationToken);
        return Ok(trophies);
    }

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
                result.ClaimedRoundResults,
                displayName = result.AdoptedDisplayName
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

        UserRecord? updated;
        try
        {
            updated = await userSync.UpdateDisplayNameAsync(userId, trimmedDisplayName, cancellationToken);
        }
        catch (UsernameAlreadyTakenException ex)
        {
            return new ProfileUsernameConflict(ex.Message);
        }

        if (updated is null)
        {
            return new ProfileNotFound();
        }

        await RefreshAuthCookieAsync(updated);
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
            request.AdoptGuestDisplayName,
            cancellationToken);

        await roomMembership.LinkClaimedPlayerSessionAsync(
            normalizedSessionId,
            userId,
            cancellationToken);

        if (!string.IsNullOrWhiteSpace(result.AdoptedDisplayName))
        {
            UserRecord? refreshed = await userSync.GetUserByIdAsync(userId, cancellationToken);
            if (refreshed is not null)
            {
                await RefreshAuthCookieAsync(refreshed);
            }
        }

        return result;
    }

    private async Task RefreshAuthCookieAsync(UserRecord user)
    {
        if (HttpContext is null)
        {
            return;
        }

        AuthenticateResult cookieAuth = await HttpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        if (cookieAuth.Succeeded && cookieAuth.Principal is not null)
        {
            ClaimsPrincipal enriched = UserSyncService.EnrichPrincipal(cookieAuth.Principal, user);
            await HttpContext.SignInAsync(
                CookieAuthenticationDefaults.AuthenticationScheme,
                enriched,
                cookieAuth.Properties);
        }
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
