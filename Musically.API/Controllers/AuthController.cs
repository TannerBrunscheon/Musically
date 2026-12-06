using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Security;

namespace Musically.API.Controllers;

/// <summary>
/// BFF OIDC authentication lifecycle and session inspection endpoints.
/// </summary>
[ApiController]
[Route("api/auth")]
public sealed class AuthController(IOptions<LogtoOptions> logtoOptions) : ControllerBase
{
    [HttpGet("login")]
    public IActionResult Login([FromQuery] string? returnUrl)
    {
        string target = string.IsNullOrEmpty(returnUrl) ? "/" : returnUrl;
        if (!SecurityGuards.IsLocalReturnUrl(target))
        {
            return BadRequest(new
            {
                error = "invalid_return_url",
                message = "returnUrl must be a local root-relative path."
            });
        }

        if (!logtoOptions.Value.IsConfigured)
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new
                {
                    error = "auth_not_configured",
                    message = "Logto OIDC authentication is not configured on this server."
                });
        }

        AuthenticationProperties properties = new() { RedirectUri = target };
        return Challenge(properties, OpenIdConnectDefaults.AuthenticationScheme);
    }

    [Authorize]
    [HttpPost("logout")]
    public async Task<IActionResult> LogoutAsync()
    {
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

    [HttpGet("signout-callback")]
    public IActionResult SignoutCallback() => Redirect("/");

    [HttpGet("me")]
    public IActionResult Me()
    {
        if (User.Identity?.IsAuthenticated != true)
        {
            return Ok(new { authenticated = false });
        }

        string? rawUserId = User.FindFirstValue(MusicallyClaimTypes.UserId);
        Guid? userId = Guid.TryParse(rawUserId, out Guid parsedId) ? parsedId : null;
        bool isAdmin = string.Equals(
            User.FindFirstValue(MusicallyClaimTypes.IsAdmin),
            "true",
            StringComparison.OrdinalIgnoreCase);

        return Ok(new
        {
            authenticated = true,
            userId,
            displayName = User.FindFirstValue(MusicallyClaimTypes.DisplayName)
                ?? User.Identity?.Name
                ?? "Player",
            avatarUrl = User.FindFirstValue(MusicallyClaimTypes.AvatarUrl),
            isAdmin
        });
    }
}
