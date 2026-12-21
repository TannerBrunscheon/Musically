using System.Security.Claims;
using Dapper;
using Microsoft.Extensions.Options;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Rooms.Postgres;
using Npgsql;

namespace Musically.Tests.Infrastructure;

public sealed class RoundPersistenceDatabaseFixture : IAsyncLifetime
{
    private const string SchemaName = "test_round_persistence";
    private string? _adminConnectionString;

    public NpgsqlDataSource? DataSource { get; private set; }

    public async Task InitializeAsync()
    {
        string? connectionString = Environment.GetEnvironmentVariable("MUSICALLY_TEST_DB");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        _adminConnectionString = connectionString;
        await using (NpgsqlConnection adminConn = new(connectionString))
        {
            await adminConn.OpenAsync();

            bool hasPgcrypto = await adminConn.ExecuteScalarAsync<bool>(
                "SELECT EXISTS (SELECT 1 FROM pg_extension WHERE extname = 'pgcrypto');");
            if (!hasPgcrypto)
            {
                try
                {
                    await adminConn.ExecuteAsync("CREATE EXTENSION IF NOT EXISTS pgcrypto;");
                }
                catch (PostgresException)
                {
                    // Ignore concurrent extension creation from sibling test fixtures.
                }
            }

            await adminConn.ExecuteAsync($"DROP SCHEMA IF EXISTS {SchemaName} CASCADE;");
            await adminConn.ExecuteAsync($"CREATE SCHEMA {SchemaName};");
        }

        NpgsqlConnectionStringBuilder csBuilder = new(connectionString)
        {
            SearchPath = $"{SchemaName},public"
        };
        DataSource = new NpgsqlDataSourceBuilder(csBuilder.ConnectionString).Build();

        await using NpgsqlConnection schemaConn = await DataSource.OpenConnectionAsync();
        await TestMigrationRunner.ApplyMigrationFilesAsync(
            schemaConn,
            "V2__core_game_tables.sql",
            "V3__room_music_source.sql",
            "V4__sixty_second_rounds_and_dual_solve.sql",
            "V5__unique_usernames.sql",
            "V6__rounds_and_songs_hierarchy.sql",
            "V7__stage_display_token.sql",
            "V8__round_queued_tracks.sql",
            "V9__room_moderation_and_blocklist.sql",
            "V10__room_options_and_reveal_speed.sql",
            "V11__room_events_and_snapshots.sql",
            "V12__tracks_release_year.sql");
    }

    public async Task DisposeAsync()
    {
        if (DataSource is not null)
        {
            await DataSource.DisposeAsync();
        }

        if (!string.IsNullOrWhiteSpace(_adminConnectionString))
        {
            await using NpgsqlConnection adminConn = new(_adminConnectionString);
            await adminConn.OpenAsync();
            await adminConn.ExecuteAsync($"DROP SCHEMA IF EXISTS {SchemaName} CASCADE;");
        }
    }

    public async Task<Guid> InsertTrackAsync(
        string rawTitle,
        string cleanTitle,
        string artistName,
        string? audioUrl,
        bool isActive,
        string providerType = "local",
        string? externalTrackId = null)
    {
        if (DataSource is null)
        {
            throw new InvalidOperationException("Database fixture is not initialized.");
        }

        Guid trackId = Guid.NewGuid();
        const string sql = """
            INSERT INTO tracks (
                track_id,
                provider_type,
                external_track_id,
                raw_title,
                clean_title,
                artist_name,
                audio_url,
                start_offset_ms,
                duration_ms,
                is_active
            ) VALUES (
                @TrackId,
                @ProviderType,
                @ExternalTrackId,
                @RawTitle,
                @CleanTitle,
                @ArtistName,
                @AudioUrl,
                0,
                30000,
                @IsActive
            );
            """;

        await using NpgsqlConnection conn = await DataSource.OpenConnectionAsync();
        await conn.ExecuteAsync(sql, new
        {
            TrackId = trackId,
            ProviderType = providerType,
            ExternalTrackId = externalTrackId,
            RawTitle = rawTitle,
            CleanTitle = cleanTitle,
            ArtistName = artistName,
            AudioUrl = audioUrl,
            IsActive = isActive
        });

        return trackId;
    }

    public async Task<(Guid HostUserId, string RoomCode, string HostToken)> CreateHostAndRoomAsync(
        string hostName,
        string ownerInstanceId = "test-replica-1",
        Guid? existingHostId = null)
    {
        if (DataSource is null)
        {
            throw new InvalidOperationException("Database fixture is not initialized.");
        }

        Guid hostUserId;
        if (existingHostId.HasValue)
        {
            hostUserId = existingHostId.Value;
        }
        else
        {
            UserSyncService userSync = new(DataSource, Options.Create(new AuthOptions()));
            UserRecord user = await userSync.UpsertUserFromPrincipalAsync(
                new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim("sub", $"sub-{Guid.NewGuid():N}"),
                    new Claim("email", $"{Guid.NewGuid():N}@musically.test"),
                    new Claim("email_verified", "true"),
                    new Claim("name", hostName)
                ],
                "oidc")));
            hostUserId = user.UserId;
        }

        PostgresRoomCreationStore creation = new(DataSource);
        CreateRoomResultDto created = await creation.CreateRoomAsync(hostUserId, hostName, 10, ownerInstanceId);
        return (hostUserId, created.RoomCode, created.HostToken);
    }
}
