using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Music;
using Musically.API.Music.Spotify;

namespace Musically.API.Controllers;

/// <summary>
/// Pluggable music provider discovery and Host Spotify Premium OAuth / playlist endpoints.
/// </summary>
[ApiController]
[Route("api/music")]
public sealed class MusicController(
    IMusicProviderRegistry providerRegistry,
    SpotifyMusicProvider spotifyProvider,
    IOptions<SpotifyOptions> spotifyOptions,
    IHostEnvironment environment) : ControllerBase
{
    [AllowAnonymous]
    [HttpGet("providers")]
    public async Task<IActionResult> GetProvidersAsync(CancellationToken cancellationToken)
    {
        Guid? callerUserId = TryGetUserId();
        IReadOnlyList<MusicProviderDescriptor> descriptors =
            await providerRegistry.GetProviderDescriptorsAsync(callerUserId, cancellationToken);
        return Ok(descriptors);
    }

    [Authorize]
    [HttpGet("spotify/connect")]
    public IActionResult ConnectSpotify([FromQuery] string? returnUrl)
    {
        if (!TryGetUserId(out Guid userId))
        {
            return Unauthorized();
        }

        string callbackUri = spotifyOptions.Value.ResolveCallbackUri(Request, environment.IsDevelopment());
        return spotifyProvider.BeginConnect(userId, returnUrl, callbackUri) switch
        {
            SpotifyConnectInvalidReturnUrl invalid => BadRequest(new
            {
                error = "invalid_return_url",
                message = invalid.Message
            }),
            SpotifyConnectNotConfigured notConfigured => StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new
                {
                    error = "spotify_not_configured",
                    message = notConfigured.Message
                }),
            SpotifyConnectRedirect redirect => RedirectWithStateCookie(redirect)
        };
    }

    private RedirectResult RedirectWithStateCookie(SpotifyConnectRedirect redirect)
    {
        Response.Cookies.Append(
            AuthConstants.SpotifyStateCookieName,
            redirect.Nonce,
            BuildStateCookieOptions(includeExpiry: true));
        return Redirect(redirect.AuthorizationUrl);
    }

    [Authorize]
    [HttpGet("spotify/callback")]
    public async Task<IActionResult> SpotifyCallbackAsync(
        [FromQuery] string? code,
        [FromQuery] string? state,
        [FromQuery] string? error,
        CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out Guid userId))
        {
            return Unauthorized();
        }

        Request.Cookies.TryGetValue(AuthConstants.SpotifyStateCookieName, out string? expectedNonce);
        Response.Cookies.Delete(AuthConstants.SpotifyStateCookieName, BuildStateCookieOptions(includeExpiry: false));

        string callbackUri = spotifyOptions.Value.ResolveCallbackUri(Request, environment.IsDevelopment());
        SpotifyCallbackOutcome outcome = await spotifyProvider.CompleteCallbackAsync(
            userId,
            code,
            state,
            error,
            callbackUri,
            expectedNonce,
            cancellationToken);

        return outcome switch
        {
            SpotifyCallbackSuccess success => Redirect(AppendQueryParam(success.ReturnUrl, "spotifyConnected", "1")),
            SpotifyCallbackDenied denied => Redirect(AppendQueryParam(denied.ReturnUrl, "spotifyError", denied.Error)),
            SpotifyCallbackUpstreamError upstream => Redirect(AppendQueryParam(upstream.ReturnUrl, "spotifyError", upstream.ErrorCode)),
            SpotifyCallbackInvalidState invalidState => BadRequest(new
            {
                error = "invalid_oauth_state",
                message = invalidState.Message
            }),
            SpotifyCallbackNotConfigured notConfigured => StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new
                {
                    error = "spotify_not_configured",
                    message = notConfigured.Message
                })
        };
    }

    [Authorize]
    [HttpDelete("spotify/disconnect")]
    public async Task<IActionResult> DisconnectSpotifyAsync(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out Guid userId))
        {
            return Unauthorized();
        }

        bool disconnected = await spotifyProvider.DisconnectAsync(userId, cancellationToken);
        return Ok(new { disconnected });
    }

    [Authorize]
    [HttpGet("spotify/token")]
    public async Task<IActionResult> GetSpotifyTokenAsync(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out Guid userId))
        {
            return Unauthorized();
        }

        return await spotifyProvider.GetAccessTokenAsync(userId, cancellationToken) switch
        {
            SpotifyTokenSuccess token => Ok(new
            {
                accessToken = token.AccessToken,
                expiresAtUtc = token.ExpiresAtUtc
            }),
            SpotifyTokenNotConfigured notConfigured => StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new
                {
                    error = "spotify_not_configured",
                    message = notConfigured.Message
                }),
            SpotifyTokenNotConnected notConnected => NotFound(new
            {
                error = "spotify_not_connected",
                message = notConnected.Message
            }),
            SpotifyTokenRefreshFailed failed => StatusCode(
                StatusCodes.Status502BadGateway,
                new
                {
                    error = "spotify_token_refresh_failed",
                    message = failed.Message
                })
        };
    }

    [Authorize]
    [HttpGet("spotify/playlists")]
    public async Task<IActionResult> GetSpotifyPlaylistsAsync(CancellationToken cancellationToken)
    {
        if (!TryGetUserId(out Guid userId))
        {
            return Unauthorized();
        }

        return await spotifyProvider.GetPlaylistsAsync(userId, cancellationToken) switch
        {
            SpotifyPlaylistsSuccess playlists => Ok(playlists.Playlists),
            SpotifyPlaylistsNotConfigured notConfigured => StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new
                {
                    error = "spotify_not_configured",
                    message = notConfigured.Message
                }),
            SpotifyPlaylistsNotConnected notConnected => NotFound(new
            {
                error = "spotify_not_connected",
                message = notConnected.Message
            }),
            SpotifyPlaylistsUpstreamError upstream => StatusCode(
                StatusCodes.Status502BadGateway,
                new
                {
                    error = "spotify_playlists_failed",
                    message = upstream.Message
                })
        };
    }

    private Guid? TryGetUserId() =>
        Guid.TryParse(User.FindFirstValue(MusicallyClaimTypes.UserId), out Guid userId)
            ? userId
            : null;

    private bool TryGetUserId(out Guid userId) =>
        Guid.TryParse(User.FindFirstValue(MusicallyClaimTypes.UserId), out userId);

    private CookieOptions BuildStateCookieOptions(bool includeExpiry)
    {
        CookieOptions options = new()
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Lax,
            Secure = !environment.IsDevelopment() || Request.IsHttps,
            Path = "/api/music/spotify/callback",
            IsEssential = true
        };

        if (includeExpiry)
        {
            options.MaxAge = TimeSpan.FromMinutes(10);
        }

        return options;
    }

    private static string AppendQueryParam(string localReturnUrl, string key, string value)
    {
        string separator = localReturnUrl.Contains('?', StringComparison.Ordinal) ? "&" : "?";
        return $"{localReturnUrl}{separator}{Uri.EscapeDataString(key)}={Uri.EscapeDataString(value)}";
    }
}
