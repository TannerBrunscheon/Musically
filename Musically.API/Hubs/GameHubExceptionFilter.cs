using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;

namespace Musically.API.Hubs;

/// <summary>
/// Translates domain validation and state errors into <see cref="HubException"/> errors cleanly
/// without duplicating try/catch blocks across every RPC method, and guards disconnect teardown.
/// </summary>
public sealed class GameHubExceptionFilter(ILogger<GameHubExceptionFilter>? logger = null) : IHubFilter
{
    private readonly ILogger<GameHubExceptionFilter> _logger = logger ?? NullLogger<GameHubExceptionFilter>.Instance;

    public async ValueTask<object?> InvokeMethodAsync(
        HubInvocationContext invocationContext,
        Func<HubInvocationContext, ValueTask<object?>> next)
    {
        try
        {
            return await next(invocationContext);
        }
        catch (HubException)
        {
            throw;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            throw new HubException(ex.Message);
        }
    }

    public async Task OnDisconnectedAsync(
        HubLifetimeContext context,
        Exception? exception,
        Func<HubLifetimeContext, Exception?, Task> next)
    {
        try
        {
            await next(context, exception);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed during SignalR disconnect teardown for connection {ConnectionId}.",
                context.Context.ConnectionId);
        }
    }
}
