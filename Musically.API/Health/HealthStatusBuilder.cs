namespace Musically.API.Health;

public sealed record HealthStatusResponse(
	string Status,
	string Service,
	string Database,
	DateTimeOffset TimestampUtc);

public static class HealthStatusBuilder
{
	public static HealthStatusResponse Build(bool dbConfigured, bool dbHealthy, DateTimeOffset utcNow)
	{
		if (!dbConfigured)
		{
			return new HealthStatusResponse("healthy", "Musically.API", "unconfigured", utcNow);
		}

		return dbHealthy
			? new HealthStatusResponse("healthy", "Musically.API", "connected", utcNow)
			: new HealthStatusResponse("degraded", "Musically.API", "unreachable", utcNow);
	}
}
