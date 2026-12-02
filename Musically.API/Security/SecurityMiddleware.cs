namespace Musically.API.Security;

/// <summary>
/// Security middleware enforcing explicit WebSocket Origin checks on SignalR hubs (CSWSH guard)
/// and CSRF protections on mutating HTTP API endpoints.
/// </summary>
public static class SecurityMiddlewareExtensions
{
    /// <summary>
    /// Rejects cross-site or missing-Origin WebSocket upgrade attempts against /hubs/* endpoints with 403 Forbidden.
    /// </summary>
    public static IApplicationBuilder UseWebSocketOriginGuard(
        this IApplicationBuilder app,
        IReadOnlyCollection<string> configuredAllowedOrigins)
    {
        return app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase))
            {
                bool isWebSocketUpgrade = context.WebSockets.IsWebSocketRequest ||
                    string.Equals(context.Request.Headers.Upgrade.ToString(), "websocket", StringComparison.OrdinalIgnoreCase);
                Microsoft.Extensions.Primitives.StringValues originValues = context.Request.Headers.Origin;
                string? origin = originValues.Count == 1 ? originValues[0] : null;

                if (originValues.Count > 1 ||
                    ((isWebSocketUpgrade || originValues.Count > 0) &&
                     !SecurityGuards.IsAllowedOrigin(
                         origin,
                         context.Request.Scheme,
                         context.Request.Host,
                         configuredAllowedOrigins)))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(new
                    {
                        error = "forbidden_origin",
                        message = "WebSocket origin is not allowed."
                    });
                    return;
                }
            }

            await next();
        });
    }

    /// <summary>
    /// Enforces Origin/Referer + X-Requested-With CSRF checks on state-mutating /api/* requests.
    /// </summary>
    public static IApplicationBuilder UseApiCsrfGuard(
        this IApplicationBuilder app,
        IReadOnlyCollection<string> configuredAllowedOrigins)
    {
        return app.Use(async (context, next) =>
        {
            if (SecurityGuards.RequiresCsrfCheck(context.Request.Method, context.Request.Path) &&
                !SecurityGuards.ValidateCsrfHeaders(
                    context.Request.Headers,
                    context.Request.Scheme,
                    context.Request.Host,
                    configuredAllowedOrigins))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new
                {
                    error = "csrf_validation_failed",
                    message = "Missing or invalid CSRF headers."
                });
                return;
            }

            await next();
        });
    }
}
