using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Primitives;
using Musically.API.Music;
using Musically.API.Music.Local;
using Musically.API.Music.Spotify;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Music;

public sealed class MediaAndCatalogControllersTests
{
    [Fact]
    public async Task MediaController_StreamsWhitelistedMp3s_Supports206Range_AndRejectsUnknownOrTraversal()
    {
        TestUserContext userContext = new() { IsAuthenticated = false };
        await using WebApplicationFactory<Program> factory = MusicProviderTestFactory.CreateFactory(userContext);
        using HttpClient client = factory.CreateClient();

        // 1. All 5 bundled demo MP3 tracks return 200 audio/mpeg
        foreach (CatalogTrackRecord demo in LocalDemoTrackCatalog.Tracks)
        {
            HttpResponseMessage fullResp = await client.GetAsync($"/media/{demo.TrackId:D}");
            Assert.Equal(HttpStatusCode.OK, fullResp.StatusCode);
            Assert.Equal("audio/mpeg", fullResp.Content.Headers.ContentType?.MediaType);
            byte[] payload = await fullResp.Content.ReadAsByteArrayAsync();
            Assert.True(payload.Length > 10_000, $"Expected >10KB MP3 payload for {demo.TrackId:D}, got {payload.Length} bytes.");
        }

        // 2. HTTP Range request returns 206 Partial Content with exact byte slice
        using HttpRequestMessage rangeReq = new(HttpMethod.Get, "/media/00000000-0000-4000-8000-000000000001");
        rangeReq.Headers.Range = new RangeHeaderValue(0, 1023);
        HttpResponseMessage rangeResp = await client.SendAsync(rangeReq);
        Assert.Equal(HttpStatusCode.PartialContent, rangeResp.StatusCode);
        Assert.Equal("audio/mpeg", rangeResp.Content.Headers.ContentType?.MediaType);
        Assert.NotNull(rangeResp.Content.Headers.ContentRange);
        Assert.Equal(0, rangeResp.Content.Headers.ContentRange!.From);
        Assert.Equal(1023, rangeResp.Content.Headers.ContentRange.To);
        byte[] slice = await rangeResp.Content.ReadAsByteArrayAsync();
        Assert.Equal(1024, slice.Length);

        // 3. Unknown GUID and path traversal attempts return 404
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/media/{Guid.NewGuid():D}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/media/..%2Fappsettings.json")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/media/00000000-0000-4000-8000-000000000001.mp3")).StatusCode);
    }

    [Fact]
    public async Task MusicController_Endpoints_EnforceAuthCsrfOAuthAndReturnPlaylists()
    {
        TestUserContext userContext = new() { IsAuthenticated = false };
        FakeSpotifyHttpHandler handler = new();
        await using WebApplicationFactory<Program> factory = MusicProviderTestFactory.CreateFactory(userContext, handler);
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("http://localhost:8080")
        });

        // 1. Anonymous GET /api/music/providers -> local connected=true, spotify connected=false
        List<MusicProviderDescriptor>? anonProviders =
            await client.GetFromJsonAsync<List<MusicProviderDescriptor>>("/api/music/providers");
        Assert.NotNull(anonProviders);
        Assert.Contains(anonProviders, p => p.ProviderType == "local" && p.Configured && p.Connected);
        Assert.Contains(anonProviders, p => p.ProviderType == "spotify" && p.Configured && !p.Connected);

        // 2. Anonymous connect/token/playlists/disconnect -> 401
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/music/spotify/connect")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/music/spotify/token")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/music/spotify/playlists")).StatusCode);

        // 3. Authenticated connect validates returnUrl and normalizes localhost -> 127.0.0.1 in Dev
        userContext.IsAuthenticated = true;
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync("/api/music/spotify/connect?returnUrl=//evil.com")).StatusCode);

        HttpResponseMessage connectResp = await client.GetAsync("/api/music/spotify/connect?returnUrl=/host");
        Assert.Equal(HttpStatusCode.Redirect, connectResp.StatusCode);
        Uri authRedirect = connectResp.Headers.Location!;
        Assert.Equal("accounts.spotify.com", authRedirect.Host);
        Dictionary<string, StringValues> query = QueryHelpers.ParseQuery(authRedirect.Query);
        Assert.Equal("http://127.0.0.1:8080/api/music/spotify/callback", query["redirect_uri"].ToString());
        string state = query["state"].ToString();

        // 4. Missing correlation cookie or tampered state returns 400 invalid_oauth_state
        using (HttpClient noCookieClient = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri("http://localhost:8080")
        }))
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await noCookieClient.GetAsync(
                $"/api/music/spotify/callback?code=valid-code&state={Uri.EscapeDataString(state)}")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await noCookieClient.GetAsync(
                "/api/music/spotify/callback?code=abc&state=tampered")).StatusCode);
        }

        // 5. Valid callback with matching correlation cookie exchanges code and redirects to /host?spotifyConnected=1
        HttpResponseMessage callbackResp = await client.GetAsync(
            $"/api/music/spotify/callback?code=valid-code&state={Uri.EscapeDataString(state)}");
        Assert.Equal(HttpStatusCode.Redirect, callbackResp.StatusCode);
        Assert.Equal("/host?spotifyConnected=1", callbackResp.Headers.Location?.ToString());

        HttpResponseMessage replayResp = await client.GetAsync(
            $"/api/music/spotify/callback?code=valid-code&state={Uri.EscapeDataString(state)}");
        Assert.Equal(HttpStatusCode.BadRequest, replayResp.StatusCode);

        // 6. Providers now reports spotify connected=true
        List<MusicProviderDescriptor>? linkedProviders =
            await client.GetFromJsonAsync<List<MusicProviderDescriptor>>("/api/music/providers");
        Assert.NotNull(linkedProviders);
        Assert.Contains(linkedProviders, p => p.ProviderType == "spotify" && p.Connected);

        // 7. Token and playlists endpoints return expected payloads
        using JsonDocument tokenDoc = JsonDocument.Parse(await (await client.GetAsync("/api/music/spotify/token")).Content.ReadAsStringAsync());
        Assert.Equal("sp-access-1", tokenDoc.RootElement.GetProperty("accessToken").GetString());

        List<SpotifyPlaylistSummary>? playlists =
            await client.GetFromJsonAsync<List<SpotifyPlaylistSummary>>("/api/music/spotify/playlists");
        Assert.NotNull(playlists);
        SpotifyPlaylistSummary playlist = Assert.Single(playlists);
        Assert.Equal("pl_trivia_90s", playlist.Id);
        Assert.Equal("90s Trivia Bangers", playlist.Name);
        Assert.Equal(2, playlist.TrackCount);

        // 8. DELETE disconnect requires CSRF headers and clears connection
        using (HttpRequestMessage noCsrf = new(HttpMethod.Delete, "/api/music/spotify/disconnect"))
        {
            noCsrf.Headers.Add("Origin", "http://localhost:8080");
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(noCsrf)).StatusCode);
        }

        using (HttpRequestMessage validDisconnect = new(HttpMethod.Delete, "/api/music/spotify/disconnect"))
        {
            validDisconnect.Headers.Add("Origin", "http://localhost:8080");
            validDisconnect.Headers.Add("X-Requested-With", "fetch");
            Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(validDisconnect)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/music/spotify/token")).StatusCode);
    }

    [Fact]
    public async Task TracksController_EnforcesAdminOnlyPolicy_AndSanitizesCrudPayloads()
    {
        TestUserContext userContext = new() { IsAuthenticated = false, IsAdmin = false };
        await using WebApplicationFactory<Program> factory = MusicProviderTestFactory.CreateFactory(userContext);
        using HttpClient client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://musically.test")
        });

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/tracks")).StatusCode);
        using (HttpRequestMessage anonPost = MusicProviderTestFactory.CreateCsrfJsonRequest(HttpMethod.Post, "/api/tracks", new { rawTitle = "Test", artistName = "Artist" }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(anonPost)).StatusCode);
        }

        userContext.IsAuthenticated = true;
        userContext.IsAdmin = false;
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/tracks")).StatusCode);
        using (HttpRequestMessage nonAdminPost = MusicProviderTestFactory.CreateCsrfJsonRequest(HttpMethod.Post, "/api/tracks", new { rawTitle = "Test", artistName = "Artist" }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(nonAdminPost)).StatusCode);
        }

        using (HttpRequestMessage nonAdminPatch = MusicProviderTestFactory.CreateCsrfJsonRequest(HttpMethod.Patch, $"/api/tracks/{Guid.NewGuid():D}", new { isActive = false }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(nonAdminPatch)).StatusCode);
        }

        using (HttpRequestMessage nonAdminDelete = MusicProviderTestFactory.CreateCsrfRequest(HttpMethod.Delete, $"/api/tracks/{Guid.NewGuid():D}"))
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(nonAdminDelete)).StatusCode);
        }

        userContext.IsAdmin = true;
        await using (Npgsql.NpgsqlConnection conn = await Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.GetRequiredService<Npgsql.NpgsqlDataSource>(factory.Services).OpenConnectionAsync())
        {
            await using Npgsql.NpgsqlCommand cmd = new(
                "DELETE FROM round_results; DELETE FROM rounds; DELETE FROM tracks WHERE track_id::text NOT LIKE '00000000-0000-4000-8000-%';",
                conn);
            await cmd.ExecuteNonQueryAsync();
        }
        List<CatalogTrackRecord>? initialTracks = await client.GetFromJsonAsync<List<CatalogTrackRecord>>("/api/tracks");
        Assert.NotNull(initialTracks);
        Assert.Equal(5, initialTracks.Count);

        using HttpRequestMessage createReq = MusicProviderTestFactory.CreateCsrfJsonRequest(
            HttpMethod.Post,
            "/api/tracks",
            new
            {
                providerType = "local",
                rawTitle = "Oliver's Army (2020 Remaster)",
                artistName = "Elvis Costello",
                audioUrl = "/media/oliver",
                durationMs = 30000
            });
        HttpResponseMessage createResp = await client.SendAsync(createReq);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        CatalogTrackRecord? created = await createResp.Content.ReadFromJsonAsync<CatalogTrackRecord>();
        Assert.NotNull(created);
        Assert.Equal("Oliver's Army", created.CleanTitle);

        using HttpRequestMessage patchReq = MusicProviderTestFactory.CreateCsrfJsonRequest(
            HttpMethod.Patch,
            $"/api/tracks/{created.TrackId:D}",
            new { rawTitle = "Electric Harbor - Live", isActive = false });
        HttpResponseMessage patchResp = await client.SendAsync(patchReq);
        Assert.Equal(HttpStatusCode.OK, patchResp.StatusCode);
        CatalogTrackRecord? updated = await patchResp.Content.ReadFromJsonAsync<CatalogTrackRecord>();
        Assert.NotNull(updated);
        Assert.Equal("Electric Harbor", updated.CleanTitle);
        Assert.False(updated.IsActive);

        using HttpRequestMessage deleteReq = MusicProviderTestFactory.CreateCsrfRequest(HttpMethod.Delete, $"/api/tracks/{created.TrackId:D}");
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(deleteReq)).StatusCode);

        using HttpRequestMessage deleteAgainReq = MusicProviderTestFactory.CreateCsrfRequest(HttpMethod.Delete, $"/api/tracks/{created.TrackId:D}");
        Assert.Equal(HttpStatusCode.NotFound, (await client.SendAsync(deleteAgainReq)).StatusCode);
    }
}
