using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Security;

namespace Musically.API.Controllers;

public sealed record InvalidReturnUrl;

public sealed record AuthNotConfigured;

public sealed record OidcChallengeRedirect(string RedirectUri);

public union LoginResolution(InvalidReturnUrl, AuthNotConfigured, OidcChallengeRedirect);

public sealed record AnonymousAuthSession;

public sealed record AuthenticatedAuthSession(
    Guid? UserId,
    string DisplayName,
    string? AvatarUrl,
    bool IsAdmin);

public union AuthSessionOutcome(AnonymousAuthSession, AuthenticatedAuthSession);

/// <summary>
/// BFF OIDC authentication lifecycle and session inspection endpoints.
/// </summary>
[ApiController]
[Route("api/auth")]
public sealed class AuthController(IOptions<LogtoOptions> logtoOptions) : ControllerBase
{
    [EnableRateLimiting("auth")]
    [HttpGet("login")]
    public IActionResult Login([FromQuery] string? returnUrl) =>
        ResolveLogin(returnUrl, logtoOptions.Value.IsConfigured) switch
        {
            InvalidReturnUrl => BadRequest(new
            {
                error = "invalid_return_url",
                message = "returnUrl must be a local root-relative path."
            }),
            AuthNotConfigured => StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new
                {
                    error = "auth_not_configured",
                    message = "Logto OIDC authentication is not configured on this server."
                }),
            OidcChallengeRedirect challenge => Challenge(
                new AuthenticationProperties { RedirectUri = challenge.RedirectUri },
                OpenIdConnectDefaults.AuthenticationScheme)
        };

    [Authorize]
    [EnableRateLimiting("auth")]
    [HttpPost("logout")]
    public async Task<IActionResult> LogoutAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string? idToken = await HttpContext.GetTokenAsync("id_token");
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

        string? endSessionUrl = logtoOptions.Value.IsConfigured
            ? SecurityGuards.BuildLogtoEndSessionUrl(
                logtoOptions.Value.Authority,
                logtoOptions.Value.ClientId,
                idToken,
                Request.Scheme,
                Request.Host,
                AuthConstants.SignedOutCallbackPath)
            : null;

        return Ok(new { loggedOut = true, endSessionUrl });
    }

    [EnableRateLimiting("auth")]
    [HttpGet("signout-callback")]
    public IActionResult SignoutCallback() => Redirect("/");

    [EnableRateLimiting("auth-me")]
    [HttpGet("me")]
    public IActionResult Me() =>
        ResolveSession(User) switch
        {
            AnonymousAuthSession => Ok(new { authenticated = false }),
            AuthenticatedAuthSession session => Ok(new
            {
                authenticated = true,
                userId = session.UserId,
                displayName = session.DisplayName,
                avatarUrl = session.AvatarUrl,
                isAdmin = session.IsAdmin
            })
        };

    public static LoginResolution ResolveLogin(string? returnUrl, bool isAuthConfigured)
    {
        string target = string.IsNullOrEmpty(returnUrl) ? "/" : returnUrl;
        if (!SecurityGuards.IsLocalReturnUrl(target))
        {
            return new InvalidReturnUrl();
        }

        return isAuthConfigured
            ? new OidcChallengeRedirect(target)
            : new AuthNotConfigured();
    }

    public static AuthSessionOutcome ResolveSession(ClaimsPrincipal user)
    {
        if (user.Identity?.IsAuthenticated != true)
        {
            return new AnonymousAuthSession();
        }

        string? rawUserId = user.FindFirstValue(MusicallyClaimTypes.UserId);
        Guid? userId = Guid.TryParse(rawUserId, out Guid parsedId) ? parsedId : null;
        bool isAdmin = string.Equals(
            user.FindFirstValue(MusicallyClaimTypes.IsAdmin),
            "true",
            StringComparison.OrdinalIgnoreCase);

        return new AuthenticatedAuthSession(
            userId,
            user.FindFirstValue(MusicallyClaimTypes.DisplayName) ?? user.Identity?.Name ?? "Player",
            user.FindFirstValue(MusicallyClaimTypes.AvatarUrl),
            isAdmin);
    }
}
