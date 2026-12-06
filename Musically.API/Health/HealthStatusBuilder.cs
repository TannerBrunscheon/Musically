using Npgsql;

namespace Musically.API.Health;

public sealed record HealthStatusResponse(
    string Status,
    string Service,
    string Database,
    DateTimeOffset TimestampUtc);

public sealed record HealthyHealthProbe(HealthStatusResponse Payload);

public sealed record UnconfiguredDevelopmentHealthProbe(HealthStatusResponse Payload);

public sealed record UnhealthyHealthProbe(HealthStatusResponse Payload);

public union HealthCheckOutcome(
    HealthyHealthProbe,
    UnconfiguredDevelopmentHealthProbe,
    UnhealthyHealthProbe);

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

    public static async Task<HealthCheckOutcome> EvaluateAsync(
        NpgsqlDataSource? db,
        bool isDevelopment,
        CancellationToken cancellationToken)
    {
        if (db is null)
        {
            HealthStatusResponse unconfigured = Build(false, false, DateTimeOffset.UtcNow);
            return isDevelopment
                ? new UnconfiguredDevelopmentHealthProbe(unconfigured)
                : new UnhealthyHealthProbe(unconfigured);
        }

        try
        {
            await using NpgsqlConnection connection = await db.OpenConnectionAsync(cancellationToken);
            await using NpgsqlCommand command = new("SELECT 1;", connection);
            _ = await command.ExecuteScalarAsync(cancellationToken);
            return new HealthyHealthProbe(Build(true, true, DateTimeOffset.UtcNow));
        }
        catch
        {
            return new UnhealthyHealthProbe(Build(true, false, DateTimeOffset.UtcNow));
        }
    }
}
