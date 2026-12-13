using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;

namespace Musically.Tests.Infrastructure;

internal static class EngineTestUtilities
{
    private static readonly JsonSerializerOptions SignalRJsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow.Add(timeout);
        while (!condition())
        {
            if (DateTime.UtcNow >= deadline)
            {
                throw new TimeoutException("Timed out waiting for condition.");
            }

            await Task.Delay(10);
        }
    }

    public static HubConnection CreateWsConnection(WebApplicationFactory<Program> factory) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, "/hubs/game"), options =>
            {
                options.Transports = HttpTransportType.WebSockets;
                options.SkipNegotiation = true;
                options.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                options.WebSocketFactory = async (_, ct) =>
                {
                    Microsoft.AspNetCore.TestHost.WebSocketClient wsClient = factory.Server.CreateWebSocketClient();
                    wsClient.ConfigureRequest = req => req.Headers.Origin = "https://musically.test";
                    return await wsClient.ConnectAsync(new Uri(factory.Server.BaseAddress, "/hubs/game"), ct);
                };
            })
            .Build();

    public static int MeasureJsonBytes<T>(T payload)
    {
        string json = JsonSerializer.Serialize(payload, SignalRJsonOptions);
        return Encoding.UTF8.GetByteCount(json);
    }
}
