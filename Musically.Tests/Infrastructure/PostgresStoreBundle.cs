using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Music.Catalog.Postgres;
using Musically.API.Persistence.Projectors;
using Musically.API.Persistence.Projectors.Postgres;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Rooms.Postgres;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.RoomState.Postgres;
using Npgsql;

namespace Musically.Tests.Infrastructure;

internal sealed class PostgresStoreBundle
{
    public PostgresStoreBundle(NpgsqlDataSource dataSource)
    {
        DataSource = dataSource;
        RawRoomCreation = new PostgresRoomCreationStore(dataSource);
        RoomCreation = new AutoUserSeedingRoomCreationStore(RawRoomCreation, dataSource);
        RoomMembership = new AutoUserSeedingRoomMembershipStore(new PostgresRoomMembershipStore(dataSource), dataSource);
        RoomRoster = new PostgresRoomRosterReader(dataSource);
        RoundStore = new PostgresRoundStore(dataSource);
        RoomLifecycle = new PostgresRoomLifecycleStore(dataSource);
        Moderation = new PostgresModerationStore(dataSource);
        PlayerPresence = new PostgresPlayerPresenceStore(dataSource);
        RoomRecovery = new PostgresRoomRecoveryStore(dataSource);
        RoomEvents = new PostgresRoomEventStore(dataSource);
        TrackCatalog = new PostgresTrackCatalogService(dataSource);
        Projector = new RoomEventRelationalProjector(
            new PostgresRoomEventProjectorBackend(dataSource),
            RoundStore,
            RoomLifecycle,
            Moderation,
            PlayerPresence,
            NullLogger<RoomEventRelationalProjector>.Instance);
    }

    public NpgsqlDataSource DataSource { get; }
    public PostgresRoomCreationStore RawRoomCreation { get; }
    public IRoomCreationStore RoomCreation { get; }
    public IRoomMembershipStore RoomMembership { get; }
    public PostgresRoomRosterReader RoomRoster { get; }
    public PostgresRoundStore RoundStore { get; }
    public PostgresRoomLifecycleStore RoomLifecycle { get; }
    public PostgresModerationStore Moderation { get; }
    public PostgresPlayerPresenceStore PlayerPresence { get; }
    public PostgresRoomRecoveryStore RoomRecovery { get; }
    public PostgresRoomEventStore RoomEvents { get; }
    public PostgresTrackCatalogService TrackCatalog { get; }
    public IRoomEventRelationalProjector Projector { get; }

    public async Task SeedTracksAsync(IEnumerable<SelectedTrack> tracks, CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO tracks (
                track_id, provider_type, external_track_id, raw_title, clean_title, artist_name,
                album_art_url, audio_url, start_offset_ms, duration_ms, release_year, is_active
            ) VALUES (
                @TrackId, @ProviderType, @ExternalTrackId, @RawTitle, @CleanTitle, @ArtistName,
                @AlbumArtUrl, @AudioUrl, @StartOffsetMs, @DurationMs, @ReleaseYear, true
            )
            ON CONFLICT (track_id) DO NOTHING;
            """;

        await using NpgsqlConnection connection = await DataSource.OpenConnectionAsync(cancellationToken);
        foreach (SelectedTrack track in tracks)
        {
            await using NpgsqlCommand cmd = new(sql, connection);
            cmd.Parameters.AddWithValue("TrackId", track.TrackId);
            cmd.Parameters.AddWithValue("ProviderType", track.ProviderType);
            cmd.Parameters.AddWithValue("ExternalTrackId", track.TrackId.ToString("N"));
            cmd.Parameters.AddWithValue("RawTitle", track.RawTitle);
            cmd.Parameters.AddWithValue("CleanTitle", track.CleanTitle);
            cmd.Parameters.AddWithValue("ArtistName", track.ArtistName);
            cmd.Parameters.AddWithValue("AlbumArtUrl", (object?)track.AlbumArtUrl ?? DBNull.Value);
            cmd.Parameters.AddWithValue("AudioUrl", (object?)track.PlaybackUri ?? DBNull.Value);
            cmd.Parameters.AddWithValue("StartOffsetMs", track.StartOffsetMs);
            cmd.Parameters.AddWithValue("DurationMs", track.DurationMs);
            cmd.Parameters.AddWithValue("ReleaseYear", (object?)track.ReleaseYear ?? DBNull.Value);
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    public EngineTestHarness CreateHarness(
        IHubContext<GameHub, IGameClient> hubContext,
        TimeProvider? timeProvider = null,
        string ownerInstanceId = "pg-node-test-1",
        IMusicProviderRegistry? providerRegistry = null,
        IRoomEventStore? roomEventStore = null,
        IRoomEventSink? roomEventSink = null,
        IRoundStore? roundStoreOverride = null,
        IRoomRecoveryStore? recoveryStoreOverride = null) =>
        EngineTestHarness.Create(
            RoomCreation,
            RoomMembership,
            RoomRoster,
            roundStoreOverride ?? RoundStore,
            RoomLifecycle,
            Moderation,
            PlayerPresence,
            recoveryStoreOverride ?? RoomRecovery,
            hubContext,
            timeProvider,
            ownerInstanceId,
            providerRegistry,
            roomEventStore ?? RoomEvents,
            roomEventSink ?? new RoomEventPersistenceHostedService(
                roomEventStore ?? RoomEvents,
                Projector));

    private sealed class AutoUserSeedingRoomCreationStore(
        PostgresRoomCreationStore inner,
        NpgsqlDataSource dataSource) : IRoomCreationStore
    {
        public async Task<CreateRoomResultDto> CreateRoomAsync(
            Guid hostUserId,
            string hostName,
            int totalRounds,
            string ownerInstanceId,
            string providerType = "local",
            string? externalPlaylistId = null,
            IReadOnlyList<Guid>? playlistTrackIds = null,
            CreateRoomHierarchyOptions? hierarchyOptions = null,
            CancellationToken cancellationToken = default)
        {
            await using (NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken))
            {
                await using NpgsqlCommand cmd = new(
                    """
                    INSERT INTO users (user_id, logto_subject, email, display_name)
                    VALUES (@UserId, @Sub, @Email, @DisplayName)
                    ON CONFLICT (user_id) DO NOTHING;
                    """,
                    conn);
                cmd.Parameters.AddWithValue("UserId", hostUserId);
                cmd.Parameters.AddWithValue("Sub", $"test-host-{hostUserId:N}");
                cmd.Parameters.AddWithValue("Email", $"test-{hostUserId:N}@musically.test");
                cmd.Parameters.AddWithValue("DisplayName", string.IsNullOrWhiteSpace(hostName) ? "Test Host" : hostName);
                await cmd.ExecuteNonQueryAsync(cancellationToken);
            }

            return await inner.CreateRoomAsync(
                hostUserId,
                hostName,
                totalRounds,
                ownerInstanceId,
                providerType,
                externalPlaylistId,
                playlistTrackIds,
                hierarchyOptions,
                cancellationToken);
        }
    }

    private sealed class AutoUserSeedingRoomMembershipStore(
        PostgresRoomMembershipStore inner,
        NpgsqlDataSource dataSource) : IRoomMembershipStore
    {
        public Task<string> JoinRoomAsHostAsync(
            string roomCode, string hostToken, Guid callerUserId, CancellationToken cancellationToken = default) =>
            inner.JoinRoomAsHostAsync(roomCode, hostToken, callerUserId, cancellationToken);

        public Task<CreateRoomResultDto> RecoverHostTokenAsync(
            string roomCode, Guid callerUserId, CancellationToken cancellationToken = default) =>
            inner.RecoverHostTokenAsync(roomCode, callerUserId, cancellationToken);

        public async Task<PlayerJoinDirectoryResult> JoinRoomAsPlayerAsync(
            string roomCode,
            string playerSessionId,
            Guid? userId,
            string displayName,
            CancellationToken cancellationToken = default)
        {
            if (userId.HasValue)
            {
                await using NpgsqlConnection conn = await dataSource.OpenConnectionAsync(cancellationToken);
                await using NpgsqlCommand cmd = new(
                    """
                    INSERT INTO users (user_id, logto_subject, email, display_name)
                    VALUES (@UserId, @Sub, @Email, @DisplayName)
                    ON CONFLICT (user_id) DO NOTHING;
                    """,
                    conn);
                cmd.Parameters.AddWithValue("UserId", userId.Value);
                cmd.Parameters.AddWithValue("Sub", $"test-player-{userId.Value:N}");
                cmd.Parameters.AddWithValue("Email", $"test-p-{userId.Value:N}@musically.test");
                cmd.Parameters.AddWithValue("DisplayName", string.IsNullOrWhiteSpace(displayName) ? "Test Player" : displayName);
                await cmd.ExecuteNonQueryAsync(cancellationToken);
            }

            return await inner.JoinRoomAsPlayerAsync(roomCode, playerSessionId, userId, displayName, cancellationToken);
        }

        public Task<RoomSyncSnapshotDto> JoinRoomAsDisplayAsync(
            string roomCode, string displayToken, CancellationToken cancellationToken = default) =>
            inner.JoinRoomAsDisplayAsync(roomCode, displayToken, cancellationToken);
    }
}
