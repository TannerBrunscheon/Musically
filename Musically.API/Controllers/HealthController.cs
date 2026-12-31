using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Musically.API.Health;
using Npgsql;

namespace Musically.API.Controllers;

/// <summary>
/// Liveness and Postgres readiness probes for local Caddy and Railway healthchecks.
/// </summary>
[ApiController]
[EnableRateLimiting("health")]
public sealed class HealthController(
    IHostEnvironment environment,
    NpgsqlDataSource? db = null) : ControllerBase
{
    [HttpGet("/health")]
    [HttpGet("/api/health")]
    public async Task<IActionResult> GetAsync(CancellationToken cancellationToken)
    {
        HealthCheckOutcome outcome = await HealthStatusBuilder.EvaluateAsync(
            db,
            environment.IsDevelopment(),
            cancellationToken);

        return outcome switch
        {
            HealthyHealthProbe healthy => Ok(healthy.Payload),
            UnconfiguredDevelopmentHealthProbe dev => Ok(dev.Payload),
            UnhealthyHealthProbe unhealthy => StatusCode(StatusCodes.Status503ServiceUnavailable, unhealthy.Payload)
        };
    }
}
