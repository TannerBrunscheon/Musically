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
}
