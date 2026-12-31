using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Musically.Tests.Integration;

public sealed class SecurityHardeningIntegrationTests : ApiIntegrationTestBase
{
    [Fact]
    public async Task AuthEndpoints_PartitionRateLimitsByForwardedClientIp()
    {
        using WebApplicationFactory<Program> factory = CreateFactory(environmentName: "Production");
        using HttpClient client = factory.CreateClient();

        const string ipA = "198.51.100.10";
        const string ipB = "198.51.100.11";

        for (int i = 0; i < 30; i++)
        {
            using HttpRequestMessage req = new(HttpMethod.Get, "/api/auth/login");
            req.Headers.Add("X-Forwarded-For", ipA);
            HttpResponseMessage resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, resp.StatusCode);
        }

        using (HttpRequestMessage throttledReq = new(HttpMethod.Get, "/api/auth/login"))
        {
            throttledReq.Headers.Add("X-Forwarded-For", ipA);
            HttpResponseMessage throttledResp = await client.SendAsync(throttledReq);
            Assert.Equal(HttpStatusCode.TooManyRequests, throttledResp.StatusCode);
            using JsonDocument json = JsonDocument.Parse(await throttledResp.Content.ReadAsStringAsync());
            Assert.Equal("rate_limit_exceeded", json.RootElement.GetProperty("error").GetString());
        }

        using (HttpRequestMessage otherIpReq = new(HttpMethod.Get, "/api/auth/login"))
        {
            otherIpReq.Headers.Add("X-Forwarded-For", ipB);
            HttpResponseMessage otherIpResp = await client.SendAsync(otherIpReq);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, otherIpResp.StatusCode);
        }
    }

    [Fact]
    public async Task HealthEndpoint_EnforcesPerIpRateLimit()
    {
        using WebApplicationFactory<Program> factory = CreateFactory(environmentName: "Production");
        using HttpClient client = factory.CreateClient();

        const string clientIp = "198.51.100.20";

        for (int i = 0; i < 60; i++)
        {
            using HttpRequestMessage req = new(HttpMethod.Get, "/api/health");
            req.Headers.Add("X-Forwarded-For", clientIp);
            HttpResponseMessage resp = await client.SendAsync(req);
            Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        }

        using HttpRequestMessage throttledReq = new(HttpMethod.Get, "/api/health");
        throttledReq.Headers.Add("X-Forwarded-For", clientIp);
        HttpResponseMessage throttledResp = await client.SendAsync(throttledReq);
        Assert.Equal(HttpStatusCode.TooManyRequests, throttledResp.StatusCode);
        using JsonDocument json = JsonDocument.Parse(await throttledResp.Content.ReadAsStringAsync());
        Assert.Equal("rate_limit_exceeded", json.RootElement.GetProperty("error").GetString());
    }
}
