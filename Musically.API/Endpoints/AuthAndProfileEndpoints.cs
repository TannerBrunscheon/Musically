using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Game;
using Musically.API.Security;

namespace Musically.API.Endpoints;

public sealed record UpdateProfileRequest(string? DisplayName);

public sealed record ClaimGuestRequest(string? PlayerSessionId);

/// <summary>
/// Maps BFF OIDC login/logout/session and authenticated profile HTTP endpoints.
/// </summary>
public static class AuthAndProfileEndpoints
{
    public static IEndpointRouteBuilder MapAuthAndProfileEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder authGroup = app.MapGroup("/api/auth");

        authGroup.MapGet("/login", (
            string? returnUrl,
            IOptions<LogtoOptions> logtoOptions) =>
        {
            string target = string.IsNullOrEmpty(returnUrl) ? "/" : returnUrl;
            if (!SecurityGuards.IsLocalReturnUrl(target))
            {
                return Results.BadRequest(new
                {
                    error = "invalid_return_url",
                    message = "returnUrl must be a local root-relative path."
                });
            }

            if (!logtoOptions.Value.IsConfigured)
            {
                return Results.Json(
                    new
                    {
                        error = "auth_not_configured",
                        message = "Logto OIDC authentication is not configured on this server."
                    },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            AuthenticationProperties properties = new() { RedirectUri = target };
            return Results.Challenge(properties, [OpenIdConnectDefaults.AuthenticationScheme]);
        });

        authGroup.MapPost("/logout", async (
            HttpContext httpContext,
            IOptions<LogtoOptions> logtoOptions) =>
        {
            string? idToken = await httpContext.GetTokenAsync("id_token");
            await httpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

            string? endSessionUrl = logtoOptions.Value.IsConfigured
                ? SecurityGuards.BuildLogtoEndSessionUrl(
                    logtoOptions.Value.Authority,
                    logtoOptions.Value.ClientId,
                    idToken,
                    httpContext.Request.Scheme,
                    httpContext.Request.Host,
                    AuthConstants.SignedOutCallbackPath)
                : null;

            return Results.Ok(new { loggedOut = true, endSessionUrl });
        }).RequireAuthorization();

        authGroup.MapGet(
            "/signout-callback",
            () => Results.Redirect("/"));

        authGroup.MapGet("/me", (ClaimsPrincipal user) =>
        {
            if (user.Identity?.IsAuthenticated != true)
            {
                return Results.Ok(new { authenticated = false });
            }

            string? rawUserId = user.FindFirstValue(MusicallyClaimTypes.UserId);
            Guid? userId = Guid.TryParse(rawUserId, out Guid parsedId) ? parsedId : null;
            bool isAdmin = string.Equals(
                user.FindFirstValue(MusicallyClaimTypes.IsAdmin),
                "true",
                StringComparison.OrdinalIgnoreCase);

            return Results.Ok(new
            {
                authenticated = true,
                userId,
                displayName = user.FindFirstValue(MusicallyClaimTypes.DisplayName)
                    ?? user.Identity?.Name
                    ?? "Player",
                avatarUrl = user.FindFirstValue(MusicallyClaimTypes.AvatarUrl),
                isAdmin
            });
        });

        RouteGroupBuilder profileGroup = app.MapGroup("/api/profile").RequireAuthorization();

        profileGroup.MapGet("/me", async (
            ClaimsPrincipal user,
            [FromServices] IUserSyncService? userSync,
            CancellationToken cancellationToken) =>
        {
            if (!Guid.TryParse(user.FindFirstValue(MusicallyClaimTypes.UserId), out Guid userId))
            {
                return Results.Unauthorized();
            }

            if (userSync is null)
            {
                return DatabaseUnavailable();
            }

            UserRecord? profile = await userSync.GetUserByIdAsync(userId, cancellationToken);
            return profile is null
                ? Results.NotFound(new { error = "profile_not_found" })
                : ToProfileResult(profile);
        });

        profileGroup.MapPatch("/me", async (
            HttpContext httpContext,
            ClaimsPrincipal user,
            [FromBody] UpdateProfileRequest request,
            [FromServices] IUserSyncService? userSync,
            CancellationToken cancellationToken) =>
        {
            if (!Guid.TryParse(user.FindFirstValue(MusicallyClaimTypes.UserId), out Guid userId))
            {
                return Results.Unauthorized();
            }

            string trimmedDisplayName = request.DisplayName?.Trim() ?? string.Empty;
            if (trimmedDisplayName.Length is < 1 or > 40)
            {
                return Results.BadRequest(new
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
                return Results.NotFound(new { error = "profile_not_found" });
            }

            AuthenticateResult cookieAuth = await httpContext.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            if (cookieAuth.Succeeded && cookieAuth.Principal is not null)
            {
                ClaimsPrincipal enriched = UserSyncService.EnrichPrincipal(cookieAuth.Principal, updated);
                await httpContext.SignInAsync(
                    CookieAuthenticationDefaults.AuthenticationScheme,
                    enriched,
                    cookieAuth.Properties);
            }

            return ToProfileResult(updated);
        });

        profileGroup.MapGet("/me/stats", async (
            ClaimsPrincipal user,
            [FromServices] IUserSyncService? userSync,
            CancellationToken cancellationToken) =>
        {
            if (!Guid.TryParse(user.FindFirstValue(MusicallyClaimTypes.UserId), out Guid userId))
            {
                return Results.Unauthorized();
            }

            if (userSync is null)
            {
                return DatabaseUnavailable();
            }

            PlayerStatsRecord stats = await userSync.GetPlayerStatsAsync(userId, cancellationToken);
            return Results.Ok(new
            {
                stats.GamesPlayed,
                stats.RoundsSolved,
                stats.TotalPoints,
                stats.AverageSolveTimeMs
            });
        });

        profileGroup.MapPost("/claim-guest", async (
            ClaimsPrincipal user,
            [FromBody] ClaimGuestRequest request,
            [FromServices] IUserSyncService? userSync,
            [FromServices] RoomEngineService roomEngine,
            CancellationToken cancellationToken) =>
        {
            if (!Guid.TryParse(user.FindFirstValue(MusicallyClaimTypes.UserId), out Guid userId))
            {
                return Results.Unauthorized();
            }

            string trimmedSessionId = request.PlayerSessionId?.Trim() ?? string.Empty;
            if (!SecurityGuards.IsValidUuidV4(trimmedSessionId))
            {
                return Results.BadRequest(new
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

            return Results.Ok(new
            {
                result.ClaimedRooms,
                result.ClaimedRoundResults
            });
        }).RequireRateLimiting("claim-guest");

        return app;
    }

    private static IResult DatabaseUnavailable() =>
        Results.Json(
            new { error = "database_unavailable", message = "Profile storage is not configured." },
            statusCode: StatusCodes.Status503ServiceUnavailable);

    private static IResult ToProfileResult(UserRecord profile) =>
        Results.Ok(new
        {
            profile.UserId,
            profile.Email,
            profile.DisplayName,
            profile.AvatarUrl,
            profile.IsAdmin
        });
}
