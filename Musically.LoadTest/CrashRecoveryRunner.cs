using System.Diagnostics;
using System.Net.Sockets;
using Dapper;
using Npgsql;

namespace Musically.LoadTest;

public static class CrashRecoveryRunner
{
    public static async Task<(double RecoveryMs, bool Passed)> KillAndRestartContainerAndVerifyAsync(
        string containerName,
        string targetUrl,
        string? dbConnectionString,
        IReadOnlyCollection<string> activeRoomCodes,
        HttpClient httpClient,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(containerName))
        {
            throw new ArgumentException("Container name is required for crash recovery verification.", nameof(containerName));
        }

        NpgsqlDataSource? dataSource = null;
        if (!string.IsNullOrWhiteSpace(dbConnectionString))
        {
            NpgsqlConnectionStringBuilder csBuilder = new(dbConnectionString) { MaxPoolSize = 2 };
            dataSource = new NpgsqlDataSourceBuilder(csBuilder.ConnectionString).Build();
        }

        try
        {
            string? ownerBefore = null;
            if (dataSource is not null && activeRoomCodes.Count > 0)
            {
                await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
                ownerBefore = await conn.ExecuteScalarAsync<string?>(
                    new CommandDefinition(
                        "SELECT owner_instance_id FROM rooms WHERE room_code = ANY(@Codes) LIMIT 1;",
                        new { Codes = activeRoomCodes.ToArray() },
                        cancellationToken: cancellationToken));
            }

            await KillContainerAsync(containerName, cancellationToken);

            DateTime postKillUtc = DateTime.UtcNow;
            long recoveryStartTs = Stopwatch.GetTimestamp();
            await StartContainerAsync(containerName, cancellationToken);

            bool healthy = false;
            for (int attempt = 0; attempt < 60; attempt++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    using CancellationTokenSource reqCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    reqCts.CancelAfter(1500);
                    using HttpResponseMessage resp = await httpClient.GetAsync($"{targetUrl}/api/health", reqCts.Token);
                    if (resp.IsSuccessStatusCode)
                    {
                        healthy = true;
                        break;
                    }
                }
                catch
                {
                    // API container is still restarting.
                }

                await Task.Delay(250, cancellationToken);
            }

            if (!healthy)
            {
                return (Stopwatch.GetElapsedTime(recoveryStartTs).TotalMilliseconds, false);
            }

            // Wait until the restarted container's RoomTickHostedService claims/heartbeats active rooms after postKillUtc.
            bool recoveredInDb = dataSource is null || activeRoomCodes.Count == 0;
            if (!recoveredInDb && dataSource is not null)
            {
                for (int attempt = 0; attempt < 40; attempt++)
                {
                    await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
                    int freshCount = await conn.ExecuteScalarAsync<int>(
                        new CommandDefinition(
                            """
                            SELECT COUNT(*)::int
                            FROM rooms
                            WHERE room_code = ANY(@Codes)
                              AND (heartbeat_utc >= @Cutoff OR owner_instance_id <> @OldOwner);
                            """,
                            new
                            {
                                Codes = activeRoomCodes.ToArray(),
                                Cutoff = postKillUtc,
                                OldOwner = ownerBefore ?? string.Empty
                            },
                            cancellationToken: cancellationToken));

                    if (freshCount >= activeRoomCodes.Count)
                    {
                        recoveredInDb = true;
                        break;
                    }

                    await Task.Delay(250, cancellationToken);
                }
            }

            double recoveryMs = Math.Round(Stopwatch.GetElapsedTime(recoveryStartTs).TotalMilliseconds, 1);
            return (recoveryMs, healthy && recoveredInDb);
        }
        finally
        {
            if (dataSource is not null)
            {
                await dataSource.DisposeAsync();
            }
        }
    }

    private static async Task KillContainerAsync(string containerName, CancellationToken cancellationToken)
    {
        if (File.Exists("/var/run/docker.sock"))
        {
            await PostDockerSocketAsync($"/containers/{Uri.EscapeDataString(containerName)}/kill?signal=SIGKILL", cancellationToken);
            return;
        }

        await RunDockerCommandAsync("kill", ["-s", "SIGKILL", containerName], cancellationToken);
    }

    private static async Task StartContainerAsync(string containerName, CancellationToken cancellationToken)
    {
        if (File.Exists("/var/run/docker.sock"))
        {
            await PostDockerSocketAsync($"/containers/{Uri.EscapeDataString(containerName)}/start", cancellationToken);
            return;
        }

        await RunDockerCommandAsync("start", [containerName], cancellationToken);
    }

    private static async Task PostDockerSocketAsync(string path, CancellationToken cancellationToken)
    {
        using SocketsHttpHandler handler = new()
        {
            ConnectCallback = async (_, ct) =>
            {
                Socket socket = new(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                await socket.ConnectAsync(new UnixDomainSocketEndPoint("/var/run/docker.sock"), ct);
                return new NetworkStream(socket, ownsSocket: true);
            }
        };
        using HttpClient client = new(handler);
        using HttpResponseMessage resp = await client.PostAsync($"http://localhost{path}", content: null, cancellationToken);
        if (!resp.IsSuccessStatusCode && (int)resp.StatusCode != 304)
        {
            string body = await resp.Content.ReadAsStringAsync(cancellationToken);
            throw new InvalidOperationException($"Docker socket POST {path} failed ({(int)resp.StatusCode}): {body}");
        }
    }

    private static async Task RunDockerCommandAsync(
        string subCommand,
        IReadOnlyList<string> args,
        CancellationToken cancellationToken)
    {
        ProcessStartInfo psi = new("docker")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add(subCommand);
        foreach (string arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using Process proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to invoke docker {subCommand}.");
        await proc.WaitForExitAsync(cancellationToken);
        if (proc.ExitCode != 0)
        {
            string err = await proc.StandardError.ReadToEndAsync(cancellationToken);
            throw new InvalidOperationException($"docker {subCommand} failed ({proc.ExitCode}): {err}");
        }
    }
}
