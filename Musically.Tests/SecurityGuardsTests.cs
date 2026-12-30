using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Controllers;
using Musically.API.Security;

namespace Musically.Tests;

public sealed class SecurityGuardsTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/host")]
    [InlineData("/join?room=AB12CD")]
    [InlineData("/profile#stats")]
    public void IsLocalReturnUrl_ValidLocalPaths_ReturnsTrue(string url)
    {
        Assert.True(SecurityGuards.IsLocalReturnUrl(url));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("host")]
    [InlineData("//evil.com")]
    [InlineData("/\\evil.com")]
    [InlineData("/host\\path")]
    [InlineData("https://evil.com/host")]
    [InlineData("http://localhost:8080/host")]
    [InlineData("/host\r\nSet-Cookie: a=b")]
    [InlineData("/host\0")]
    public void IsLocalReturnUrl_InvalidOrExternalPaths_ReturnsFalse(string? url)
    {
        Assert.False(SecurityGuards.IsLocalReturnUrl(url));
    }

    [Fact]
    public void IsAllowedOrigin_MatchesConfiguredAndSameOriginOnly()
    {
        string[] configured = ["https://musically.example.com/"];

        Assert.True(SecurityGuards.IsAllowedOrigin(
            "https://MUSICALLY.example.com",
            "https",
            new HostString("other.local"),
            configured));

        Assert.True(SecurityGuards.IsAllowedOrigin(
            "https://app.example.com:8443",
            "https",
            new HostString("app.example.com:8443"),
            []));

        Assert.False(SecurityGuards.IsAllowedOrigin(
            "https://evil.com",
            "https",
            new HostString("app.example.com"),
            configured));

        Assert.False(SecurityGuards.IsAllowedOrigin(
            "null",
            "https",
            new HostString("app.example.com"),
            configured));

        Assert.False(SecurityGuards.IsAllowedOrigin(
            null,
            "https",
            new HostString("app.example.com"),
            configured));
    }

    [Fact]
    public void ValidateCsrfHeaders_EnforcesOriginAndRequestedWithHeader()
    {
        string[] configured = ["https://musically.example.com"];

        DefaultHttpContext valid = new();
        valid.Request.Scheme = "https";
        valid.Request.Host = new HostString("musically.example.com");
        valid.Request.Headers.Origin = "https://musically.example.com";
        valid.Request.Headers["X-Requested-With"] = "fetch";
        Assert.True(SecurityGuards.ValidateCsrfHeaders(
            valid.Request.Headers,
            valid.Request.Scheme,
            valid.Request.Host,
            configured));

        DefaultHttpContext missingHeader = new();
        missingHeader.Request.Scheme = "https";
        missingHeader.Request.Host = new HostString("musically.example.com");
        missingHeader.Request.Headers.Origin = "https://musically.example.com";
        Assert.False(SecurityGuards.ValidateCsrfHeaders(
            missingHeader.Request.Headers,
            missingHeader.Request.Scheme,
            missingHeader.Request.Host,
            configured));

        DefaultHttpContext untrustedOrigin = new();
        untrustedOrigin.Request.Scheme = "https";
        untrustedOrigin.Request.Host = new HostString("musically.example.com");
        untrustedOrigin.Request.Headers.Origin = "https://attacker.com";
        untrustedOrigin.Request.Headers["X-Requested-With"] = "fetch";
        Assert.False(SecurityGuards.ValidateCsrfHeaders(
            untrustedOrigin.Request.Headers,
            untrustedOrigin.Request.Scheme,
            untrustedOrigin.Request.Host,
            configured));
    }

    [Theory]
    [InlineData("Admin@Example.com", "admin@example.com", true, false, true)]
    [InlineData("admin@example.com", "  ADMIN@example.com ", true, false, true)]
    [InlineData("admin@example.com", "admin@example.com", false, false, false)]
    [InlineData("admin@example.com", "admin@example.com", true, true, false)]
    [InlineData("admin@example.com", "other@example.com", true, false, false)]
    [InlineData("", "admin@example.com", true, false, false)]
    [InlineData("admin@example.com", null, true, false, false)]
    public void ShouldBootstrapAdmin_EnforcesVerifiedEmailAndZeroAdmins(
        string? bootstrapEmail,
        string? userEmail,
        bool emailVerified,
        bool anyExistingAdmin,
        bool expected)
    {
        bool actual = SecurityGuards.ShouldBootstrapAdmin(
            bootstrapEmail,
            userEmail,
            emailVerified,
            anyExistingAdmin);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("550e8400-e29b-41d4-a716-446655440000", true)]
    [InlineData("550E8400-E29B-41D4-8716-446655440000", true)]
    [InlineData("550e8400-e29b-11d4-a716-446655440000", false)] // UUIDv1
    [InlineData("550e8400-e29b-41d4-1716-446655440000", false)] // invalid variant
    [InlineData("550e8400e29b41d4a716446655440000", false)] // missing hyphens
    [InlineData("not-a-uuid", false)]
    [InlineData(null, false)]
    public void IsValidUuidV4_ValidatesCanonicalV4Only(string? value, bool expected)
    {
        Assert.Equal(expected, SecurityGuards.IsValidUuidV4(value));
    }

    [Fact]
    public void HostTokenHashing_GeneratesVerifiableConstantTimeDigest()
    {
        string token = SecurityGuards.GenerateHostToken();
        string otherToken = SecurityGuards.GenerateHostToken();

        Assert.NotEqual(token, otherToken);
        Assert.True(token.Length >= 40);

        string hash = SecurityGuards.HashHostToken(token);
        Assert.Equal(64, hash.Length);
        Assert.True(SecurityGuards.VerifyHostToken(token, hash));
        Assert.False(SecurityGuards.VerifyHostToken(otherToken, hash));
        Assert.False(SecurityGuards.VerifyHostToken(token, "not-hex"));
    }

    [Fact]
    public void BuildLogtoEndSessionUrl_ConstructsExpectedQueryParameters()
    {
        string? url = SecurityGuards.BuildLogtoEndSessionUrl(
            "https://auth.example.com/oidc/",
            "musically-web-bff",
            "header.payload.sig",
            "https",
            new HostString("play.example.com"),
            "/api/auth/signout-callback");

        Assert.NotNull(url);
        Assert.StartsWith("https://auth.example.com/oidc/session/end?", url, StringComparison.Ordinal);
        Assert.Contains("client_id=musically-web-bff", url, StringComparison.Ordinal);
        Assert.Contains("id_token_hint=header.payload.sig", url, StringComparison.Ordinal);
        Assert.Contains(
            "post_logout_redirect_uri=https%3A%2F%2Fplay.example.com%2Fapi%2Fauth%2Fsignout-callback",
            url,
            StringComparison.Ordinal);

        Assert.Null(SecurityGuards.BuildLogtoEndSessionUrl(
            null,
            "musically-web-bff",
            null,
            "https",
            new HostString("play.example.com"),
            "/api/auth/signout-callback"));

        Assert.False(SecurityGuards.RequiresCsrfCheck(HttpMethods.Post, "/api/auth/callback"));
        Assert.True(SecurityGuards.RequiresCsrfCheck(HttpMethods.Post, "/api/auth/logout"));

        DefaultHttpContext duplicateOrigin = new();
        duplicateOrigin.Request.Scheme = "https";
        duplicateOrigin.Request.Host = new HostString("musically.example.com");
        duplicateOrigin.Request.Headers.Append("Origin", "https://musically.example.com");
        duplicateOrigin.Request.Headers.Append("Origin", "https://attacker.com");
        duplicateOrigin.Request.Headers["X-Requested-With"] = "fetch";
        Assert.False(SecurityGuards.ValidateCsrfHeaders(
            duplicateOrigin.Request.Headers,
            duplicateOrigin.Request.Scheme,
            duplicateOrigin.Request.Host,
            ["https://musically.example.com"]));
    }

    [Fact]
    public void SignoutCallback_RedirectsToRoot()
    {
        AuthController controller = new(Options.Create(new LogtoOptions()));

        IActionResult result = controller.SignoutCallback();

        RedirectResult redirect = Assert.IsType<RedirectResult>(result);
        Assert.Equal("/", redirect.Url);
    }
}
