using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Xml.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Auth;
using Musically.Tests.Infrastructure;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Trace;
using PostgreSignalR;

namespace Musically.Tests;

/// <summary>
/// Real PostgreSQL infrastructure tests (Data Protection key ring, SignalR backplane, OTel health tracing)
/// executed whenever MUSICALLY_TEST_DB is configured.
/// </summary>
[Collection(nameof(PostgresPersistenceCollection))]
public sealed class PostgresInfrastructureAndHealthTests(PostgresDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task DataProtectionXmlRepository_RoundTripsKeysInPostgres()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        PostgresXmlRepository repoA = new(fixture.DataSource, NullLogger<PostgresXmlRepository>.Instance);
        XElement keyXml = new("key", new XAttribute("id", Guid.NewGuid()), new XElement("secret", "abc"));
        repoA.StoreElement(keyXml, "key-test-1");

        PostgresXmlRepository repoB = new(fixture.DataSource, NullLogger<PostgresXmlRepository>.Instance);
        IReadOnlyCollection<XElement> loaded = repoB.GetAllElements();

        Assert.Contains(loaded, el => (string?)el.Attribute("id") == (string?)keyXml.Attribute("id"));

        // Verify full IDataProtectionProvider key persistence across two isolated ServiceProviders
        ServiceCollection servicesA = new();
        servicesA.AddLogging();
        servicesA.AddSingleton(fixture.DataSource);
        servicesA.AddDataProtection().SetApplicationName("MusicallyTest").PersistKeysToPostgres(servicesA);
        await using ServiceProvider spA = servicesA.BuildServiceProvider();
        IDataProtector protectorA = spA.GetRequiredService<IDataProtectionProvider>().CreateProtector("CookieAuth");
        string protectedPayload = protectorA.Protect("session-secret-payload");

        ServiceCollection servicesB = new();
        servicesB.AddLogging();
        servicesB.AddSingleton(fixture.DataSource);
        servicesB.AddDataProtection().SetApplicationName("MusicallyTest").PersistKeysToPostgres(servicesB);
        await using ServiceProvider spB = servicesB.BuildServiceProvider();
        IDataProtector protectorB = spB.GetRequiredService<IDataProtectionProvider>().CreateProtector("CookieAuth");
        Assert.Equal("session-secret-payload", protectorB.Unprotect(protectedPayload));
    }

    [Fact]
    public async Task PostgresBackplane_InitializesPayloadTableOnSharedDataSource()
    {
        if (fixture.DataSource is null)
        {
            return;
        }

        WebApplicationBuilder builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton<NpgsqlDataSource>(_ => fixture.DataSource);
        builder.Services
            .AddSignalR()
            .AddPostgresBackplane(fixture.DataSource, options =>
            {
                options.Prefix = "musictrivia";
                options.ChannelRouting = ChannelRouting.Shared;
            })
            .AddBackplaneTablePayloadStrategy(options =>
            {
                options.AutomaticCleanup = true;
                options.AutomaticCleanupTtlMs = 5000;
                options.AutomaticCleanupIntervalMs = 60000;
            });

        await using WebApplication app = builder.Build();
        await app.InitializePostgresBackplanePayloadTableAsync();

        await using NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync();
        await using NpgsqlCommand existsCmd = new(
            "SELECT EXISTS (SELECT 1 FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'backplane_payloads');",
            conn);
        Assert.Equal(true, await existsCmd.ExecuteScalarAsync());
    }

    [Fact]
    public async Task HealthEndpoint_EmitsNpgsqlClientSpanUnderAspNetCoreServerTrace()
    {
        string? connectionString = Environment.GetEnvironmentVariable("MUSICALLY_TEST_DB");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        ConcurrentQueue<Activity> exported = new();

        await using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Staging");
            builder.UseSetting("DBConnectionString", connectionString);
            builder.UseSetting("Cors:AllowedOrigins:0", "https://musically.test");
            builder.ConfigureServices(services =>
            {
                services.ConfigureOpenTelemetryTracerProvider((_, tracing) =>
                    tracing.AddProcessor(new SimpleActivityExportProcessor(new InMemoryPostgresActivityExporter(exported))));
            });
        });

        using HttpClient client = factory.Server.CreateClient();
        const string expectedTraceId = "5af92f3577b34da6a3ce929d0e0e4799";
        using HttpRequestMessage request = new(HttpMethod.Get, "/health");
        request.Headers.TryAddWithoutValidation(
            "traceparent",
            $"00-{expectedTraceId}-00f067aa0ba902b7-01");

        HttpResponseMessage response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        Assert.Contains(
            exported,
            a => a.Kind == ActivityKind.Server &&
                 string.Equals(a.TraceId.ToHexString(), expectedTraceId, StringComparison.OrdinalIgnoreCase));

        Assert.Contains(
            exported,
            a => a.Kind == ActivityKind.Client &&
                 string.Equals(a.TraceId.ToHexString(), expectedTraceId, StringComparison.OrdinalIgnoreCase) &&
                 a.Source.Name.Contains("Npgsql", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class InMemoryPostgresActivityExporter(ConcurrentQueue<Activity> exported) : BaseExporter<Activity>
    {
        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (Activity activity in batch)
            {
                exported.Enqueue(activity);
            }

            return ExportResult.Success;
        }
    }
}
