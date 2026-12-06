using System.Security.Claims;
using Musically.API.Auth;
using Musically.API.Controllers;
using Musically.API.Health;

namespace Musically.Tests;

public sealed class HealthStatusBuilderTests
{
	[Fact]
	public void Build_WhenDatabaseUnconfigured_ReturnsHealthyUnconfigured()
	{
		DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

		HealthStatusResponse result = HealthStatusBuilder.Build(dbConfigured: false, dbHealthy: false, now);

		Assert.Equal("healthy", result.Status);
		Assert.Equal("Musically.API", result.Service);
		Assert.Equal("unconfigured", result.Database);
		Assert.Equal(now, result.TimestampUtc);
	}

	[Fact]
	public void Build_WhenDatabaseHealthy_ReturnsHealthyConnected()
	{
		DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

		HealthStatusResponse result = HealthStatusBuilder.Build(dbConfigured: true, dbHealthy: true, now);

		Assert.Equal("healthy", result.Status);
		Assert.Equal("connected", result.Database);
	}

	[Fact]
	public void Build_WhenDatabaseUnreachable_ReturnsDegradedUnreachable()
	{
		DateTimeOffset now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

		HealthStatusResponse result = HealthStatusBuilder.Build(dbConfigured: true, dbHealthy: false, now);

		Assert.Equal("degraded", result.Status);
		Assert.Equal("unreachable", result.Database);
	}

	[Fact]
	public async Task EvaluateAsync_WhenDatabaseUnconfigured_ReturnsUnionByEnvironment()
	{
		HealthCheckOutcome devOutcome = await HealthStatusBuilder.EvaluateAsync(null, isDevelopment: true, CancellationToken.None);
		HealthCheckOutcome prodOutcome = await HealthStatusBuilder.EvaluateAsync(null, isDevelopment: false, CancellationToken.None);

		UnconfiguredDevelopmentHealthProbe dev = Assert.IsType<UnconfiguredDevelopmentHealthProbe>(devOutcome.Value);
		Assert.Equal("unconfigured", dev.Payload.Database);

		UnhealthyHealthProbe prod = Assert.IsType<UnhealthyHealthProbe>(prodOutcome.Value);
		Assert.Equal("unconfigured", prod.Payload.Database);

		HealthStatusResponse withSha = HealthStatusBuilder.Build(true, true, DateTimeOffset.UtcNow, "abc1234 ");
		Assert.Equal("abc1234", withSha.CommitSha);
		Assert.Null(HealthStatusBuilder.Build(false, false, DateTimeOffset.UtcNow, "  ").CommitSha);
	}

	[Fact]
	public void AuthController_ResolveLoginAndSession_ReturnsExpectedUnionCases()
	{
		Assert.IsType<InvalidReturnUrl>(AuthController.ResolveLogin("https://evil.example", isAuthConfigured: true).Value);
		Assert.IsType<AuthNotConfigured>(AuthController.ResolveLogin("/host", isAuthConfigured: false).Value);
		OidcChallengeRedirect challenge = Assert.IsType<OidcChallengeRedirect>(AuthController.ResolveLogin("/host", isAuthConfigured: true).Value);
		Assert.Equal("/host", challenge.RedirectUri);

		Assert.IsType<AnonymousAuthSession>(AuthController.ResolveSession(new ClaimsPrincipal(new ClaimsIdentity())).Value);

		Guid userId = Guid.NewGuid();
		ClaimsPrincipal authed = new(new ClaimsIdentity(
		[
			new Claim(MusicallyClaimTypes.UserId, userId.ToString()),
			new Claim(MusicallyClaimTypes.DisplayName, "DJ Tanner"),
			new Claim(MusicallyClaimTypes.IsAdmin, "true")
		],
			authenticationType: "Cookies"));

		AuthenticatedAuthSession session = Assert.IsType<AuthenticatedAuthSession>(AuthController.ResolveSession(authed).Value);
		Assert.Equal(userId, session.UserId);
		Assert.Equal("DJ Tanner", session.DisplayName);
		Assert.True(session.IsAdmin);
	}
}
