using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Engine;
using Musically.API.Game.Grains;
using Musically.API.Gateways;
using Musically.API.Music.Spotify;
using Musically.Tests.Infrastructure;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace Musically.Tests.Integration;

public sealed class ProfileAndTelemetryIntegrationTests : ApiIntegrationTestBase
{
    private sealed class StubUserSyncService(Guid userId) : IUserSyncService
    {
        public string CurrentDisplayName { get; private set; } = "Test Host";
        public string? LastClaimedSessionId { get; private set; }

        public Task<UserRecord> UpsertUserFromPrincipalAsync(
            ClaimsPrincipal principal,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<UserRecord?> GetUserByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult<UserRecord?>(id == userId
                ? new UserRecord(userId, "test-subject", "host@musically.test", CurrentDisplayName, null, false)
                : null);

        public Task<UserRecord?> UpdateDisplayNameAsync(
            Guid id,
            string displayName,
            CancellationToken cancellationToken = default)
        {
            if (id != userId)
            {
                return Task.FromResult<UserRecord?>(null);
            }

            if (string.Equals(displayName.Trim(), "TakenName", StringComparison.OrdinalIgnoreCase))
            {
                throw new UsernameAlreadyTakenException(displayName.Trim());
            }

            CurrentDisplayName = displayName.Trim();
            return Task.FromResult<UserRecord?>(
                new UserRecord(userId, "test-subject", "host@musically.test", CurrentDisplayName, null, false));
        }

        public Task<PlayerStatsRecord> GetPlayerStatsAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PlayerStatsRecord(GamesPlayed: 4, RoundsSolved: 9, TotalPoints: 7450L, AverageSolveTimeMs: 3120));

        public Task<ClaimGuestResult> ClaimGuestHistoryAsync(
            Guid id,
            string normalizedPlayerSessionId,
            CancellationToken cancellationToken = default)
        {
            LastClaimedSessionId = normalizedPlayerSessionId;
            return Task.FromResult(new ClaimGuestResult(ClaimedRooms: 2, ClaimedRoundResults: 5));
        }
    }

    private sealed class InMemoryActivityExporter(ConcurrentQueue<Activity> exported) : BaseExporter<Activity>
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

    [Fact]
    public async Task ProfileEndpoints_ValidateAuthInputAndDbAvailability()
    {
        TestUserContext userContext = new() { IsAuthenticated = false };
        await using WebApplicationFactory<Program> factory = CreateFactory(testUser: userContext);
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("https://musically.test")
        });

        // 1. Anonymous callers receive 401 on all profile endpoints
        using (HttpRequestMessage anonPatch = CreateCsrfJsonRequest(HttpMethod.Patch, "/api/profile/me", new { displayName = "Guest" }))
        {
            HttpResponseMessage resp = await client.SendAsync(anonPatch);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }

        HttpResponseMessage anonStats = await client.GetAsync("/api/profile/me/stats");
        Assert.Equal(HttpStatusCode.Unauthorized, anonStats.StatusCode);

        string validUuidV4 = Guid.NewGuid().ToString("D");
        using (HttpRequestMessage anonClaim = CreateCsrfJsonRequest(HttpMethod.Post, "/api/profile/claim-guest", new { playerSessionId = validUuidV4 }))
        {
            HttpResponseMessage resp = await client.SendAsync(anonClaim);
            Assert.Equal(HttpStatusCode.Unauthorized, resp.StatusCode);
        }

        // 2. Authenticated validation errors return 400 even when DB is unavailable
        userContext.IsAuthenticated = true;

        foreach (string invalidName in new[] { "", "   ", new string('a', 41) })
        {
            using HttpRequestMessage badPatch = CreateCsrfJsonRequest(HttpMethod.Patch, "/api/profile/me", new { displayName = invalidName });
            HttpResponseMessage badPatchResp = await client.SendAsync(badPatch);
            Assert.Equal(HttpStatusCode.BadRequest, badPatchResp.StatusCode);
        }

        string nonV4Uuid = "11111111-1111-1111-8111-111111111111";
        string nonHyphenatedUuid = Guid.NewGuid().ToString("N");
        foreach (string invalidSid in new[] { "", "not-a-uuid", nonV4Uuid, nonHyphenatedUuid })
        {
            using HttpRequestMessage badClaim = CreateCsrfJsonRequest(HttpMethod.Post, "/api/profile/claim-guest", new { playerSessionId = invalidSid });
            HttpResponseMessage badClaimResp = await client.SendAsync(badClaim);
            Assert.Equal(HttpStatusCode.BadRequest, badClaimResp.StatusCode);
        }

        // 3. Valid authenticated payloads return 503 database_unavailable when DB is not configured
        using (HttpRequestMessage validPatchNoDb = CreateCsrfJsonRequest(HttpMethod.Patch, "/api/profile/me", new { displayName = "Valid Name" }))
        {
            HttpResponseMessage resp = await client.SendAsync(validPatchNoDb);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
        }

        HttpResponseMessage statsNoDb = await client.GetAsync("/api/profile/me/stats");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, statsNoDb.StatusCode);

        using (HttpRequestMessage validClaimNoDb = CreateCsrfJsonRequest(HttpMethod.Post, "/api/profile/claim-guest", new { playerSessionId = validUuidV4 }))
        {
            HttpResponseMessage resp = await client.SendAsync(validClaimNoDb);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
        }
    }

    [Fact]
    public async Task ProfileEndpoints_WithUserSync_UpdatesProfileReturnsStatsLinksLiveRoomAndRateLimits()
    {
        TestUserContext userContext = new() { IsAuthenticated = true };
        StubUserSyncService stubUserSync = new(userContext.UserId);

        EngineTestHarness.TestRoomStateObserver stateObserver = new();
        await using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Development");
                builder.ConfigureAppConfiguration((_, configBuilder) =>
                {
                    configBuilder.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["DBConnectionString"] = null,
                        ["Cors:AllowedOrigins:0"] = "https://musically.test"
                    });
                });

                builder.ConfigureServices(services =>
                {
                    services.AddSingleton(userContext);
                    services.AddSingleton<IUserSyncService>(stubUserSync);
                    services.AddSingleton<IRoomRuntimeObserver>(stateObserver);
                    const string testScheme = "TestCookie";
                    services.AddAuthentication(options =>
                        {
                            options.DefaultScheme = testScheme;
                            options.DefaultAuthenticateScheme = testScheme;
                            options.DefaultChallengeScheme = testScheme;
                        })
                        .AddScheme<AuthenticationSchemeOptions, TestCookieAuthHandler>(testScheme, _ => { });
                });
            });

        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://musically.test")
        });

        // 1. PATCH /api/profile/me updates display name
        using (HttpRequestMessage patchReq = CreateCsrfJsonRequest(HttpMethod.Patch, "/api/profile/me", new { displayName = "  Updated Host  " }))
        {
            HttpResponseMessage patchResp = await client.SendAsync(patchReq);
            Assert.Equal(HttpStatusCode.OK, patchResp.StatusCode);
            using JsonDocument patchJson = JsonDocument.Parse(await patchResp.Content.ReadAsStringAsync());
            Assert.Equal("Updated Host", patchJson.RootElement.GetProperty("displayName").GetString());
        }

        // 2. GET /api/profile/me/stats returns stats payload
        HttpResponseMessage statsResp = await client.GetAsync("/api/profile/me/stats");
        Assert.Equal(HttpStatusCode.OK, statsResp.StatusCode);
        using (JsonDocument statsJson = JsonDocument.Parse(await statsResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal(4, statsJson.RootElement.GetProperty("gamesPlayed").GetInt32());
            Assert.Equal(9, statsJson.RootElement.GetProperty("roundsSolved").GetInt32());
            Assert.Equal(7450L, statsJson.RootElement.GetProperty("totalPoints").GetInt64());
            Assert.Equal(3120, statsJson.RootElement.GetProperty("averageSolveTimeMs").GetInt32());
        }

        // 3. Connect host + guest over SignalR, then claim via POST /api/profile/claim-guest -> flips live IsRegistered
        TaskCompletionSource<IReadOnlyList<PlayerSummaryDto>> claimedRosterTcs = new(
            TaskCreationOptions.RunContinuationsAsynchronously);

        await using HubConnection hostConnection = CreateHubConnection(factory);

        hostConnection.On<int, IReadOnlyList<PlayerSummaryDto>>("RoomRosterUpdated", (_, top) =>
        {
            if (top.Any(p => p.IsRegistered))
            {
                claimedRosterTcs.TrySetResult(top);
            }
        });

        await hostConnection.StartAsync();
        CreateRoomResultDto room = await hostConnection.InvokeAsync<CreateRoomResultDto>(
            "CreateGameRoom",
            "Host",
            5,
            1,
            "local",
            null,
            null,
            ScoringMode.Absolute,
            (RoomOptionsDto?)null,
            (MatchEventSettingsDto?)null);

        userContext.IsAuthenticated = false;
        await using HubConnection guestConnection = CreateHubConnection(factory);

        await guestConnection.StartAsync();
        string guestSessionIdUpper = Guid.NewGuid().ToString("D").ToUpperInvariant();
        string guestSessionIdLower = guestSessionIdUpper.ToLowerInvariant();
        await guestConnection.InvokeAsync("JoinRoomAsPlayer", room.RoomCode, guestSessionIdUpper, "Guest Player");

        userContext.IsAuthenticated = true;
        using (HttpRequestMessage claimReq = CreateCsrfJsonRequest(HttpMethod.Post, "/api/profile/claim-guest", new { playerSessionId = guestSessionIdUpper }))
        {
            HttpResponseMessage claimResp = await client.SendAsync(claimReq);
            Assert.Equal(HttpStatusCode.OK, claimResp.StatusCode);
            using JsonDocument claimJson = JsonDocument.Parse(await claimResp.Content.ReadAsStringAsync());
            Assert.Equal(2, claimJson.RootElement.GetProperty("claimedRooms").GetInt32());
            Assert.Equal(5, claimJson.RootElement.GetProperty("claimedRoundResults").GetInt32());
            Assert.Equal(guestSessionIdLower, stubUserSync.LastClaimedSessionId);
        }

        IReadOnlyList<PlayerSummaryDto> updatedRoster = await claimedRosterTcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Single(updatedRoster);
        Assert.True(updatedRoster[0].IsRegistered);

        // Second claim by another user must NOT overwrite live player.UserId
        RoomMembershipService roomMembership = factory.Services.GetRequiredService<RoomMembershipService>();
        Guid intruderUserId = Guid.NewGuid();
        await roomMembership.LinkClaimedPlayerSessionAsync(guestSessionIdLower, intruderUserId, CancellationToken.None);
        Assert.True(stateObserver.TryGetRoom(room.RoomCode, out RoomRuntimeState? roomState));
        Assert.NotNull(roomState);
        Assert.Equal(userContext.UserId, roomState.PlayersBySessionId[guestSessionIdLower].UserId);

        // 4. Exhaust remaining 9 permits (10 total per minute) -> 11th request returns 429 rate_limit_exceeded
        for (int i = 0; i < 9; i++)
        {
            using HttpRequestMessage permittedReq = CreateCsrfJsonRequest(HttpMethod.Post, "/api/profile/claim-guest", new { playerSessionId = guestSessionIdLower });
            HttpResponseMessage permittedResp = await client.SendAsync(permittedReq);
            Assert.Equal(HttpStatusCode.OK, permittedResp.StatusCode);
        }

        using HttpRequestMessage throttledReq = CreateCsrfJsonRequest(HttpMethod.Post, "/api/profile/claim-guest", new { playerSessionId = guestSessionIdLower });
        HttpResponseMessage throttledResp = await client.SendAsync(throttledReq);
        Assert.Equal(HttpStatusCode.TooManyRequests, throttledResp.StatusCode);
        using JsonDocument throttledJson = JsonDocument.Parse(await throttledResp.Content.ReadAsStringAsync());
        Assert.Equal("rate_limit_exceeded", throttledJson.RootElement.GetProperty("error").GetString());

        // 5. Anonymous GET /api/profile/suggest-username returns a non-empty music handle; duplicate PATCH returns 409 Conflict
        userContext.IsAuthenticated = false;
        HttpResponseMessage suggestResp = await client.GetAsync("/api/profile/suggest-username?roomCode=" + room.RoomCode);
        Assert.Equal(HttpStatusCode.OK, suggestResp.StatusCode);
        using JsonDocument suggestJson = JsonDocument.Parse(await suggestResp.Content.ReadAsStringAsync());
        string? suggested = suggestJson.RootElement.GetProperty("username").GetString();
        Assert.False(string.IsNullOrWhiteSpace(suggested));

        userContext.IsAuthenticated = true;
        using HttpRequestMessage conflictReq = CreateCsrfJsonRequest(HttpMethod.Patch, "/api/profile/me", new { displayName = "TakenName" });
        HttpResponseMessage conflictResp = await client.SendAsync(conflictReq);
        Assert.Equal(HttpStatusCode.Conflict, conflictResp.StatusCode);
        using JsonDocument conflictJson = JsonDocument.Parse(await conflictResp.Content.ReadAsStringAsync());
        Assert.Equal("username_taken", conflictJson.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task OpenTelemetry_PropagatesTraceparentAndEmitsAspNetCoreAndHttpClientSpans()
    {
        ConcurrentQueue<Activity> exported = new();

        await using WebApplicationFactory<Program> factory = CreateFactory().WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.ConfigureOpenTelemetryTracerProvider((_, tracing) =>
                    tracing.AddProcessor(new SimpleActivityExportProcessor(new InMemoryActivityExporter(exported))));
            });
        });

        using HttpClient client = factory.Server.CreateClient();
        const string expectedTraceId = "4bf92f3577b34da6a3ce929d0e0e4736";
        using HttpRequestMessage request = new(HttpMethod.Get, "/health");
        request.Headers.TryAddWithoutValidation(
            "traceparent",
            $"00-{expectedTraceId}-00f067aa0ba902b7-01");

        HttpResponseMessage response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Verify HttpClient instrumentation captures outbound HTTP client spans from registered factories.
        using HttpClient spotifyClient = factory.Services
            .GetRequiredService<IHttpClientFactory>()
            .CreateClient(SpotifyMusicProvider.HttpClientName);

        Activity? parentActivity = new Activity("outbound-test").SetParentId(
            ActivityTraceId.CreateFromString(expectedTraceId),
            ActivitySpanId.CreateRandom(),
            ActivityTraceFlags.Recorded);
        parentActivity.Start();
        try
        {
            using HttpRequestMessage outboundReq = new(HttpMethod.Get, "https://127.0.0.1:1/unreachable");
            await Assert.ThrowsAnyAsync<Exception>(() => spotifyClient.SendAsync(outboundReq));
        }
        finally
        {
            parentActivity.Stop();
        }

        Assert.Contains(
            exported,
            a => a.Kind == ActivityKind.Server &&
                 string.Equals(a.TraceId.ToHexString(), expectedTraceId, StringComparison.OrdinalIgnoreCase));

        Assert.Contains(
            exported,
            a => a.Kind == ActivityKind.Client &&
                 a.Source.Name.Contains("Http", StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(a.TraceId.ToHexString(), expectedTraceId, StringComparison.OrdinalIgnoreCase));
    }
}
