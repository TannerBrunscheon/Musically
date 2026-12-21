using System.Reflection;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Musically.API.Hubs;

namespace Musically.Tests.Game;

public sealed class GameHubExceptionFilterTests
{
    [Fact]
    public async Task InvokeMethodAsync_TranslatesArgumentAndInvalidOperationExceptionsVerbatimToHubException()
    {
        GameHubExceptionFilter filter = new();
        HubInvocationContext invocationContext = CreateInvocationContext();

        HubException argEx = await Assert.ThrowsAsync<HubException>(async () =>
            await filter.InvokeMethodAsync(invocationContext, _ => throw new ArgumentException("Exact invalid arg message")));
        Assert.Equal("Exact invalid arg message", argEx.Message);

        HubException opEx = await Assert.ThrowsAsync<HubException>(async () =>
            await filter.InvokeMethodAsync(invocationContext, _ => throw new InvalidOperationException("Exact invalid op message")));
        Assert.Equal("Exact invalid op message", opEx.Message);
    }

    [Fact]
    public async Task InvokeMethodAsync_PreservesExistingHubExceptionAndReturnValue()
    {
        GameHubExceptionFilter filter = new();
        HubInvocationContext invocationContext = CreateInvocationContext();

        HubException thrown = new("Already translated");
        HubException caught = await Assert.ThrowsAsync<HubException>(async () =>
            await filter.InvokeMethodAsync(invocationContext, _ => throw thrown));
        Assert.Same(thrown, caught);

        object? result = await filter.InvokeMethodAsync(invocationContext, _ => ValueTask.FromResult<object?>("ok-result"));
        Assert.Equal("ok-result", result);
    }

    [Fact]
    public async Task OnDisconnectedAsync_LogsWarningAndSwallowsCleanupFailure()
    {
        RecordingWarningLogger logger = new();
        GameHubExceptionFilter filter = new(logger);
        using DummyHub hub = new();
        HubLifetimeContext lifetimeContext = new(new StubHubCallerContext("conn-drop-1"), new EmptyServiceProvider(), hub);

        await filter.OnDisconnectedAsync(
            lifetimeContext,
            exception: null,
            (_, _) => throw new InvalidOperationException("Cleanup boom"));

        (LogLevel level, string message) = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains("conn-drop-1", message);
    }

    private static HubInvocationContext CreateInvocationContext()
    {
        DummyHub hub = new();
        MethodInfo method = typeof(DummyHub).GetMethod(nameof(DummyHub.Ping))!;
        return new HubInvocationContext(
            new StubHubCallerContext("conn-invoke-1"),
            new EmptyServiceProvider(),
            hub,
            method,
            []);
    }

    private sealed class DummyHub : Hub
    {
        public string Ping() => "pong";
    }

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private sealed class RecordingWarningLogger : ILogger<GameHubExceptionFilter>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private sealed class StubHubCallerContext(string connectionId) : HubCallerContext
    {
        public override string ConnectionId => connectionId;
        public override string? UserIdentifier => null;
        public override ClaimsPrincipal? User => null;
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
        public override IFeatureCollection Features { get; } = new FeatureCollection();
        public override CancellationToken ConnectionAborted => CancellationToken.None;
        public override void Abort() { }
    }
}
