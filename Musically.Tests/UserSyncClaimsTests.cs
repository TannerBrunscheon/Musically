using System.Security.Claims;
using Musically.API.Auth;

namespace Musically.Tests;

public sealed class UserSyncClaimsTests
{
    [Fact]
    public void ExtractOidcClaims_NormalizesEmailAndReadsFlags()
    {
        ClaimsPrincipal principal = new(new ClaimsIdentity(
        [
            new Claim("sub", "logto-subj-123"),
            new Claim("email", "  Player.One@Example.COM "),
            new Claim("email_verified", "true"),
            new Claim("name", "Player One"),
            new Claim("picture", "https://cdn.example.com/avatar.png")
        ],
        "oidc"));

        ExtractedOidcClaims extracted = UserSyncService.ExtractOidcClaims(principal);

        Assert.Equal("logto-subj-123", extracted.LogtoSubject);
        Assert.Equal("player.one@example.com", extracted.Email);
        Assert.True(extracted.EmailVerified);
        Assert.Equal("Player One", extracted.DisplayName);
        Assert.Equal("https://cdn.example.com/avatar.png", extracted.AvatarUrl);
    }

    [Fact]
    public void ExtractOidcClaims_MissingSubject_ThrowsInvalidOperationException()
    {
        ClaimsPrincipal principal = new(new ClaimsIdentity([new Claim("email", "a@b.com")], "oidc"));

        Assert.Throws<InvalidOperationException>(() => UserSyncService.ExtractOidcClaims(principal));
    }

    [Fact]
    public void EnrichPrincipal_ReplacesManagedClaimsCleanly()
    {
        ClaimsPrincipal source = new(new ClaimsIdentity(
        [
            new Claim("sub", "subj-1"),
            new Claim(MusicallyClaimTypes.IsAdmin, "false")
        ],
        AuthConstants.CookieName));

        UserRecord user = new(
            Guid.Parse("11111111-1111-4111-8111-111111111111"),
            "subj-1",
            "host@example.com",
            "Host Name",
            "https://cdn.example.com/a.png",
            IsAdmin: true);

        ClaimsPrincipal enriched = UserSyncService.EnrichPrincipal(source, user);

        Assert.Equal("11111111-1111-4111-8111-111111111111", enriched.FindFirstValue(MusicallyClaimTypes.UserId));
        Assert.Equal("true", enriched.FindFirstValue(MusicallyClaimTypes.IsAdmin));
        Assert.Single(enriched.FindAll(MusicallyClaimTypes.IsAdmin));
        Assert.Equal("Host Name", enriched.FindFirstValue(MusicallyClaimTypes.DisplayName));
    }

    [Fact]
    public void OidcClaimsMapper_FallsBackToPreferredUsername_AndHandlesAvatarRemoval()
    {
        ClaimsPrincipal principal = new(new ClaimsIdentity(
        [
            new Claim("sub", "subj-2"),
            new Claim("preferred_username", "VinylSpin"),
            new Claim("email_verified", "1")
        ],
        "oidc"));

        ExtractedOidcClaims extracted = OidcClaimsMapper.ExtractOidcClaims(principal);
        Assert.True(extracted.EmailVerified);
        Assert.Equal("VinylSpin", extracted.DisplayName);
        Assert.Null(extracted.AvatarUrl);

        ClaimsPrincipal enriched = OidcClaimsMapper.EnrichPrincipal(
            principal,
            new UserRecord(Guid.NewGuid(), "subj-2", null, "VinylSpin", null, IsAdmin: false));
        Assert.Null(enriched.FindFirstValue(MusicallyClaimTypes.AvatarUrl));
        Assert.Equal("false", enriched.FindFirstValue(MusicallyClaimTypes.IsAdmin));
    }
}
