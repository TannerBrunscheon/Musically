using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Musically.API.Persistence.Music.Connections;
using Musically.API.Security;

namespace Musically.API.Music.Spotify;

internal sealed class SpotifyOAuthClient(
    IHttpClientFactory httpClientFactory,
    IOptions<SpotifyOptions> options,
    IDataProtectionProvider dataProtectionProvider,
    IMusicConnectionStore connectionStore,
    TimeProvider timeProvider)
{
    private readonly IDataProtector _refreshTokenProtector = dataProtectionProvider.CreateProtector(SpotifyMusicProvider.RefreshTokenProtectorPurpose);
    private readonly IDataProtector _oauthStateProtector = dataProtectionProvider.CreateProtector(SpotifyMusicProvider.OAuthStateProtectorPurpose);

    public SpotifyConnectOutcome BeginConnect(Guid userId, string? returnUrl, string callbackUri)
    {
        string targetReturnUrl = string.IsNullOrWhiteSpace(returnUrl) ? "/host" : returnUrl.Trim();
        if (!SecurityGuards.IsLocalReturnUrl(targetReturnUrl))
        {
            return new SpotifyConnectInvalidReturnUrl("returnUrl must be a local root-relative path.");
        }

        SpotifyOptions opts = options.Value;
        if (!opts.IsConfigured)
        {
            return new SpotifyConnectNotConfigured("Spotify OAuth integration is not configured on this server.");
        }

        string nonce = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        SpotifyOAuthStatePayload payload = new(
            userId,
            targetReturnUrl,
            nonce,
            timeProvider.GetUtcNow().AddMinutes(10));

        string protectedState = _oauthStateProtector.Protect(JsonSerializer.Serialize(payload, SpotifyHttpHelpers.JsonOptions));

        string authorizeUrl =
            $"{SpotifyHttpHelpers.AccountsAuthorizeEndpoint.AbsoluteUri}" +
            $"?client_id={Uri.EscapeDataString(opts.ClientId!.Trim())}" +
            "&response_type=code" +
            $"&redirect_uri={Uri.EscapeDataString(callbackUri)}" +
            $"&scope={Uri.EscapeDataString(opts.EffectiveScopes)}" +
            $"&state={Uri.EscapeDataString(protectedState)}";

        return new SpotifyConnectRedirect(authorizeUrl, nonce);
    }

    public async Task<SpotifyCallbackOutcome> CompleteCallbackAsync(
        Guid currentUserId,
        string? code,
        string? state,
        string? error,
        string callbackUri,
        string? expectedNonce,
        CancellationToken cancellationToken)
    {
        SpotifyOptions opts = options.Value;
        if (!opts.IsConfigured)
        {
            return new SpotifyCallbackNotConfigured("Spotify OAuth integration is not configured on this server.");
        }

        if (string.IsNullOrWhiteSpace(state))
        {
            return new SpotifyCallbackInvalidState("Missing OAuth state parameter.");
        }

        SpotifyOAuthStatePayload? payload;
        try
        {
            string json = _oauthStateProtector.Unprotect(state);
            payload = JsonSerializer.Deserialize<SpotifyOAuthStatePayload>(json, SpotifyHttpHelpers.JsonOptions);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return new SpotifyCallbackInvalidState("OAuth state signature is invalid.");
        }

        if (payload is null ||
            payload.UserId != currentUserId ||
            payload.ExpiresAtUtc <= timeProvider.GetUtcNow() ||
            !SecurityGuards.IsLocalReturnUrl(payload.ReturnUrl))
        {
            return new SpotifyCallbackInvalidState("OAuth state is expired or does not match the signed-in user.");
        }

        if (string.IsNullOrWhiteSpace(expectedNonce) ||
            string.IsNullOrWhiteSpace(payload.Nonce) ||
            !CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(payload.Nonce),
                Encoding.UTF8.GetBytes(expectedNonce.Trim())))
        {
            return new SpotifyCallbackInvalidState("OAuth state correlation cookie is missing or invalid.");
        }

        if (!string.IsNullOrWhiteSpace(error))
        {
            return new SpotifyCallbackDenied(payload.ReturnUrl, error.Trim());
        }

        if (string.IsNullOrWhiteSpace(code))
        {
            return new SpotifyCallbackInvalidState("Spotify authorization code is missing.");
        }

        HttpClient client = httpClientFactory.CreateClient(SpotifyMusicProvider.HttpClientName);
        using HttpRequestMessage tokenRequest = SpotifyHttpHelpers.CreateTokenRequest(
            opts,
            new Dictionary<string, string>
            {
                ["grant_type"] = "authorization_code",
                ["code"] = code.Trim(),
                ["redirect_uri"] = callbackUri
            });

        using HttpResponseMessage tokenResponse = await client.SendAsync(tokenRequest, cancellationToken);
        if (!tokenResponse.IsSuccessStatusCode)
        {
            return new SpotifyCallbackUpstreamError(payload.ReturnUrl, "token_exchange_failed");
        }

        SpotifyTokenApiResponse? tokenBody = await SpotifyHttpHelpers.ReadJsonAsync<SpotifyTokenApiResponse>(tokenResponse, cancellationToken);
        if (tokenBody is null ||
            string.IsNullOrWhiteSpace(tokenBody.AccessToken) ||
            string.IsNullOrWhiteSpace(tokenBody.RefreshToken))
        {
            return new SpotifyCallbackUpstreamError(payload.ReturnUrl, "token_response_invalid");
        }

        using HttpRequestMessage meRequest = new(HttpMethod.Get, SpotifyHttpHelpers.ApiMeEndpoint);
        meRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", tokenBody.AccessToken);

        using HttpResponseMessage meResponse = await client.SendAsync(meRequest, cancellationToken);
        if (!meResponse.IsSuccessStatusCode)
        {
            return new SpotifyCallbackUpstreamError(payload.ReturnUrl, "profile_lookup_failed");
        }

        SpotifyMeApiResponse? meBody = await SpotifyHttpHelpers.ReadJsonAsync<SpotifyMeApiResponse>(meResponse, cancellationToken);
        if (meBody is null || string.IsNullOrWhiteSpace(meBody.Id))
        {
            return new SpotifyCallbackUpstreamError(payload.ReturnUrl, "profile_response_invalid");
        }

        string encryptedRefreshToken = _refreshTokenProtector.Protect(tokenBody.RefreshToken.Trim());
        string grantedScopes = string.IsNullOrWhiteSpace(tokenBody.Scope)
            ? opts.EffectiveScopes
            : tokenBody.Scope.Trim();

        await connectionStore.UpsertConnectionAsync(
            currentUserId,
            SpotifyMusicProvider.ProviderId,
            meBody.Id.Trim(),
            encryptedRefreshToken,
            grantedScopes,
            cancellationToken);

        return new SpotifyCallbackSuccess(payload.ReturnUrl);
    }

    public async Task<SpotifyTokenOutcome> GetAccessTokenAsync(Guid userId, CancellationToken cancellationToken)
    {
        SpotifyOptions opts = options.Value;
        if (!opts.IsConfigured)
        {
            return new SpotifyTokenNotConfigured("Spotify OAuth integration is not configured on this server.");
        }

        UserMusicConnectionRecord? existing = await connectionStore.GetConnectionAsync(userId, SpotifyMusicProvider.ProviderId, cancellationToken);
        if (existing is null)
        {
            return new SpotifyTokenNotConnected("No Spotify account is connected for the current user.");
        }

        string refreshToken;
        try
        {
            refreshToken = _refreshTokenProtector.Unprotect(existing.EncryptedRefreshToken);
        }
        catch (CryptographicException)
        {
            return new SpotifyTokenRefreshFailed("Stored Spotify credentials could not be decrypted. Please reconnect Spotify.");
        }

        HttpClient client = httpClientFactory.CreateClient(SpotifyMusicProvider.HttpClientName);
        using HttpRequestMessage refreshRequest = SpotifyHttpHelpers.CreateTokenRequest(
            opts,
            new Dictionary<string, string>
            {
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = refreshToken
            });

        using HttpResponseMessage refreshResponse = await client.SendAsync(refreshRequest, cancellationToken);
        if (!refreshResponse.IsSuccessStatusCode)
        {
            return new SpotifyTokenRefreshFailed($"Spotify token refresh failed with status {(int)refreshResponse.StatusCode}.");
        }

        SpotifyTokenApiResponse? tokenBody = await SpotifyHttpHelpers.ReadJsonAsync<SpotifyTokenApiResponse>(refreshResponse, cancellationToken);
        if (tokenBody is null || string.IsNullOrWhiteSpace(tokenBody.AccessToken))
        {
            return new SpotifyTokenRefreshFailed("Spotify token refresh returned an empty access token.");
        }

        if (!string.IsNullOrWhiteSpace(tokenBody.RefreshToken))
        {
            string rotatedEncrypted = _refreshTokenProtector.Protect(tokenBody.RefreshToken.Trim());
            string nextScopes = string.IsNullOrWhiteSpace(tokenBody.Scope)
                ? existing.Scopes
                : tokenBody.Scope.Trim();

            await connectionStore.UpsertConnectionAsync(
                userId,
                SpotifyMusicProvider.ProviderId,
                existing.ExternalAccountId,
                rotatedEncrypted,
                nextScopes,
                cancellationToken);
        }

        int expiresInSeconds = tokenBody.ExpiresIn > 0 ? tokenBody.ExpiresIn : 3600;
        DateTimeOffset expiresAtUtc = timeProvider.GetUtcNow().AddSeconds(expiresInSeconds);
        return new SpotifyTokenSuccess(tokenBody.AccessToken.Trim(), expiresAtUtc);
    }
}
