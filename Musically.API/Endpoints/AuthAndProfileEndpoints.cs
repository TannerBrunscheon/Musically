using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Security;

namespace Musically.API.Endpoints;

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

        app.MapGet("/api/profile/me", async (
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
                return Results.Json(
                    new { error = "database_unavailable", message = "Profile storage is not configured." },
                    statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            UserRecord? profile = await userSync.GetUserByIdAsync(userId, cancellationToken);
            return profile is null
                ? Results.NotFound(new { error = "profile_not_found" })
                : Results.Ok(new
                {
                    profile.UserId,
                    profile.Email,
                    profile.DisplayName,
                    profile.AvatarUrl,
                    profile.IsAdmin
                });
        }).RequireAuthorization();

        return app;
    }
}
