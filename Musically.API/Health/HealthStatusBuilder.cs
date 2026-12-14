using Npgsql;

namespace Musically.API.Health;

public sealed record HealthStatusResponse(
    string Status,
    string Service,
    string Database,
    DateTimeOffset TimestampUtc,
    string? CommitSha = null);

public sealed record HealthyHealthProbe(HealthStatusResponse Payload);

public sealed record UnconfiguredDevelopmentHealthProbe(HealthStatusResponse Payload);

public sealed record UnhealthyHealthProbe(HealthStatusResponse Payload);

public union HealthCheckOutcome(
    HealthyHealthProbe,
    UnconfiguredDevelopmentHealthProbe,
    UnhealthyHealthProbe);

public static class HealthStatusBuilder
{
    public static HealthStatusResponse Build(
        bool dbConfigured,
        bool dbHealthy,
        DateTimeOffset utcNow,
        string? commitSha = null)
    {
        string? normalizedSha = string.IsNullOrWhiteSpace(commitSha) ? null : commitSha.Trim();

        if (!dbConfigured)
        {
            return new HealthStatusResponse("healthy", "Musically.API", "unconfigured", utcNow, normalizedSha);
        }

        return dbHealthy
            ? new HealthStatusResponse("healthy", "Musically.API", "connected", utcNow, normalizedSha)
            : new HealthStatusResponse("degraded", "Musically.API", "unreachable", utcNow, normalizedSha);
    }

    public static string? ResolveRuntimeCommitSha() =>
        Environment.GetEnvironmentVariable("RAILWAY_GIT_COMMIT_SHA") is { Length: > 0 } sha
            ? sha.Trim()
            : null;

    public static async Task<HealthCheckOutcome> EvaluateAsync(
        NpgsqlDataSource? db,
        bool isDevelopment,
        CancellationToken cancellationToken)
    {
        string? commitSha = ResolveRuntimeCommitSha();

        if (db is null)
        {
            HealthStatusResponse unconfigured = Build(false, false, DateTimeOffset.UtcNow, commitSha);
            return isDevelopment
                ? new UnconfiguredDevelopmentHealthProbe(unconfigured)
                : new UnhealthyHealthProbe(unconfigured);
        }

        try
        {
            await using NpgsqlConnection connection = await db.OpenConnectionAsync(cancellationToken);
            await using NpgsqlCommand command = new("SELECT 1;", connection);
            _ = await command.ExecuteScalarAsync(cancellationToken);
            return new HealthyHealthProbe(Build(true, true, DateTimeOffset.UtcNow, commitSha));
        }
        catch
        {
            return new UnhealthyHealthProbe(Build(true, false, DateTimeOffset.UtcNow, commitSha));
        }
    }
}
