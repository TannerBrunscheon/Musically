using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Musically.API.Auth;

namespace Musically.API.Controllers;

public sealed record DevLoginRequest(
    string Email,
    string DisplayName,
    bool IsAdmin = false);

/// <summary>
/// Strictly gated local/CI authentication helper for automated browser E2E testing.
/// Returns 404 everywhere outside Development/Testing or when Auth:EnableDevLogin is false.
/// </summary>
[ApiController]
[Route("api/dev/auth")]
public sealed class DevAuthController(
    IHostEnvironment environment,
    IOptions<AuthOptions> authOptions,
    IUserSyncService? userSyncService = null) : ControllerBase
{
    public static bool IsEnabled(IHostEnvironment environment, AuthOptions options) =>
        (environment.IsDevelopment() || environment.IsEnvironment("Testing")) &&
        options.EnableDevLogin;

    [HttpPost("login")]
    public async Task<IActionResult> LoginAsync(
        [FromBody] DevLoginRequest request,
        CancellationToken cancellationToken)
    {
        if (!IsEnabled(environment, authOptions.Value))
        {
            return NotFound();
        }

        string email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        string displayName = request.DisplayName?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@', StringComparison.Ordinal))
        {
            return BadRequest(new
            {
                error = "invalid_email",
                message = "A valid email address is required."
            });
        }

        if (displayName.Length is < 1 or > 40)
        {
            return BadRequest(new
            {
                error = "invalid_display_name",
                message = "DisplayName must be between 1 and 40 characters."
            });
        }

        if (userSyncService is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                error = "database_unavailable",
                message = "Database persistence is unavailable for dev login."
            });
        }

        ClaimsIdentity identity = new(
            [
                new Claim("sub", $"dev:{email}"),
                new Claim("email", email),
                new Claim("email_verified", "true"),
                new Claim("name", displayName),
                new Claim("preferred_username", displayName)
            ],
            CookieAuthenticationDefaults.AuthenticationScheme);

        ClaimsPrincipal syntheticPrincipal = new(identity);
        UserRecord user = await userSyncService.UpsertUserFromPrincipalAsync(syntheticPrincipal, cancellationToken);
        UserRecord effectiveUser = request.IsAdmin && !user.IsAdmin
            ? user with { IsAdmin = true }
            : user;

        ClaimsPrincipal enrichedPrincipal = UserSyncService.EnrichPrincipal(syntheticPrincipal, effectiveUser);
        await HttpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            enrichedPrincipal);

        return Ok(new
        {
            authenticated = true,
            userId = effectiveUser.UserId,
            displayName = effectiveUser.DisplayName,
            avatarUrl = effectiveUser.AvatarUrl,
            isAdmin = effectiveUser.IsAdmin
        });
    }
}
