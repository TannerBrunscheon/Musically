using Microsoft.AspNetCore.Mvc;
using Musically.API.Health;
using Npgsql;

namespace Musically.API.Controllers;

/// <summary>
/// Liveness and Postgres readiness probes for local Caddy and Railway healthchecks.
/// </summary>
[ApiController]
public sealed class HealthController(
    IHostEnvironment environment,
    NpgsqlDataSource? db = null) : ControllerBase
{
    [HttpGet("/health")]
    [HttpGet("/api/health")]
    public async Task<IActionResult> GetAsync(CancellationToken cancellationToken)
    {
        if (db is null)
        {
            HealthStatusResponse unconfiguredPayload = HealthStatusBuilder.Build(false, false, DateTimeOffset.UtcNow);
            return environment.IsDevelopment()
                ? Ok(unconfiguredPayload)
                : StatusCode(StatusCodes.Status503ServiceUnavailable, unconfiguredPayload);
        }

        try
        {
            await using NpgsqlConnection connection = await db.OpenConnectionAsync(cancellationToken);
            await using NpgsqlCommand command = new("SELECT 1;", connection);
            _ = await command.ExecuteScalarAsync(cancellationToken);
            return Ok(HealthStatusBuilder.Build(true, true, DateTimeOffset.UtcNow));
        }
        catch
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                HealthStatusBuilder.Build(true, false, DateTimeOffset.UtcNow));
        }
    }
}
