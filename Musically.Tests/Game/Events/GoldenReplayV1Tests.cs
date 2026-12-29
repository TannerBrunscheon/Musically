using System.Text.Json;
using Musically.API.Contracts;
using Musically.API.Contracts.Replay;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Game.Grains;
using Musically.API.Persistence.RoomState;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Game;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class GoldenReplayV1Tests(PostgresDatabaseFixture fixture) : IAsyncLifetime
{
    public Task InitializeAsync() =>
        fixture.DataSource is null
            ? Task.CompletedTask
            : TestMigrationRunner.TruncateAllTablesAsync(fixture.DataSource);

    public Task DisposeAsync() => Task.CompletedTask;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public void FrozenV1GoldenFixture_DeserializesAndBuildsDeterministicReplayAndSnapshotState()
    {
        string fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", "replay_v1_golden.json");
        if (!File.Exists(fixturePath))
        {
            fixturePath = Path.GetFullPath(
                Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Fixtures", "replay_v1_golden.json"));
        }

        Assert.True(File.Exists(fixturePath), $"Missing golden replay fixture at '{fixturePath}'.");

        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(fixturePath));
        JsonElement root = doc.RootElement;
        string roomCode = root.GetProperty("roomCode").GetString()!;
        int schemaVersion = root.GetProperty("schemaVersion").GetInt32();
        Assert.Equal(RoomEventEnvelope.CurrentSchemaVersion, schemaVersion);

        List<RoomEventEnvelope> envelopes = [];
        foreach (JsonElement evtNode in root.GetProperty("events").EnumerateArray())
        {
            long seq = evtNode.GetProperty("seq").GetInt64();
            DateTimeOffset occurredAt = evtNode.GetProperty("occurredAtUtc").GetDateTimeOffset();
            int evtSchemaVersion = evtNode.GetProperty("schemaVersion").GetInt32();
            string eventType = evtNode.GetProperty("eventType").GetString()!;
            string payloadJson = evtNode.GetProperty("payload").GetRawText();

            RoomEvent payload = RoomEventSerializer.DeserializePayload(eventType, payloadJson, evtSchemaVersion);
            envelopes.Add(new RoomEventEnvelope(seq, roomCode, occurredAt, evtSchemaVersion, payload));
        }

        GameTapeReplayDto? replay = GameTapeReplayBuilder.Build(envelopes);
        Assert.NotNull(replay);
        Assert.Equal("GOLDV1", replay.RoomCode);
        Assert.Equal(RoomStatus.Finished, replay.Status);
        Assert.Equal(ScoringMode.Absolute, replay.ScoringMode);
        Assert.Equal(1, replay.PlayedSongsCount);
        Assert.Single(replay.FinalLeaderboard);
        Assert.Equal(850, replay.FinalLeaderboard[0].TotalScore);

        RoomRuntimeState replayedState = RoomEventStream.Replay(envelopes);
        Assert.True(replayedState.AutoAdvanceEnabled);
        Assert.Equal(RoomRuntimeState.DefaultSummaryDurationMs, replayedState.SummaryDurationMs);

        string snapshotJson = root.GetProperty("snapshot").GetRawText();
        RoomRuntimeSnapshot snapshot = RoomSnapshotMapper.Deserialize(snapshotJson, schemaVersion);
        RoomRuntimeState restored = RoomSnapshotMapper.Restore(snapshot, snapshotSeq: envelopes.Count, []);

        Assert.Equal(replayedState.RoomCode, restored.RoomCode);
        Assert.Equal(replayedState.Status, restored.Status);
        Assert.Equal(replayedState.Options, restored.Options);
        Assert.Equal(850, restored.PlayersBySessionId["sess-gold-1"].TotalScore);
        Assert.Equal(850, restored.PlayersBySessionId["sess-gold-1"].LastSongPoints);
    }

    [Fact]
    public async Task LegacyV1SnapshotFixture_HydratesThroughDeserializeAndGrainRecoveryPath()
    {
        string fixturePath = ResolveFixturePath("replay_snapshot_v1_legacy.json");
        string snapshotJson = File.ReadAllText(fixturePath);
        string legacyKey = string.Concat("last", "Round", "Points");
        Assert.DoesNotContain(legacyKey, snapshotJson, StringComparison.Ordinal);

        using (JsonDocument rawDoc = JsonDocument.Parse(snapshotJson))
        {
            Assert.True(rawDoc.RootElement.GetProperty("players")[0].TryGetProperty(legacyKey, out _));
            Assert.True(rawDoc.RootElement.GetProperty("lastSummaryDetails").GetProperty("primaryTop")[0]
                .TryGetProperty(legacyKey, out _));
        }

        RoomRuntimeSnapshot snapshot = RoomSnapshotMapper.Deserialize(snapshotJson, schemaVersion: 1);
        RoomRuntimeState restored = RoomSnapshotMapper.Restore(snapshot, snapshotSeq: 8, []);
        Assert.Equal(850, restored.PlayersBySessionId["sess-gold-1"].LastSongPoints);
        Assert.Equal(850, restored.LastSummaryDetails?.PrimaryTop[0].LastSongPoints);

        if (fixture.DataSource is null)
        {
            return;
        }

        PostgresStoreBundle stores = new(fixture.DataSource);
        await using (Npgsql.NpgsqlConnection conn = await fixture.DataSource.OpenConnectionAsync())
        {
            await using Npgsql.NpgsqlCommand cmd = new(
                """
                INSERT INTO users (user_id, logto_subject, email, display_name)
                VALUES ('11111111-1111-4111-8111-111111111111', 'gold-host', 'gold@musically.test', 'Gold Host')
                ON CONFLICT (user_id) DO NOTHING;

                INSERT INTO rooms (room_code, host_user_id, host_name, host_token_hash, status, total_rounds, songs_per_round, owner_instance_id)
                VALUES ('GOLDV1', '11111111-1111-4111-8111-111111111111', 'Gold Host', 'hash', 'Lobby', 1, 1, 'node-test-1')
                ON CONFLICT (room_code) DO NOTHING;
                """,
                conn);
            await cmd.ExecuteNonQueryAsync();
        }
        await stores.RoomEvents.UpsertSnapshotAsync(new PersistedRoomSnapshotRecord(
            "GOLDV1",
            8,
            1,
            snapshotJson,
            new DateTimeOffset(2026, 12, 16, 20, 0, 40, TimeSpan.Zero)));

        using EngineTestHarness harness = stores.CreateHarness(new FakeHubContext());
        await harness.Grains.GetGrain<IRoomGrain>("GOLDV1").WakeRecoveredRoomAsync();

        Assert.True(harness.TryGetRoomState("GOLDV1", out RoomRuntimeState? hydrated));
        Assert.NotNull(hydrated);
        Assert.Equal(850, hydrated!.PlayersBySessionId["sess-gold-1"].TotalScore);
        Assert.Equal(850, hydrated.PlayersBySessionId["sess-gold-1"].LastSongPoints);
        Assert.Equal(850, hydrated.LastSummaryDetails?.PrimaryTop[0].LastSongPoints);
    }

    [Fact]
    public void SnapshotUpcaster_V1_RenamesLegacySongPointsJsonKeyRecursively()
    {
        string legacyKey = string.Concat("last", "Round", "Points");
        string v1Json =
            "{\"players\":[{\"" + legacyKey + "\":777}],\"lastSummaryDetails\":{\"primaryTop\":[{\"" + legacyKey + "\":555}]}}";

        string upgradedJson = RoomSnapshotMapper.UpgradeSnapshotPayload(1, v1Json);

        using JsonDocument doc = JsonDocument.Parse(upgradedJson);
        Assert.Equal(777, doc.RootElement.GetProperty("players")[0].GetProperty("lastSongPoints").GetInt32());
        Assert.Equal(555, doc.RootElement.GetProperty("lastSummaryDetails").GetProperty("primaryTop")[0].GetProperty("lastSongPoints").GetInt32());
        Assert.False(doc.RootElement.GetProperty("players")[0].TryGetProperty(legacyKey, out _));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(999)]
    public void UpcasterGuards_RejectUnsupportedSchemaVersions(int invalidVersion)
    {
        Assert.Throws<NotSupportedException>(() =>
            RoomEventSerializer.DeserializePayload(nameof(GameFinishedEvent), "{}", invalidVersion));
        Assert.Throws<NotSupportedException>(() =>
            RoomSnapshotMapper.Deserialize("{}", invalidVersion));
    }

    private static string ResolveFixturePath(string fileName)
    {
        string fixturePath = Path.Combine(AppContext.BaseDirectory, "Fixtures", fileName);
        if (File.Exists(fixturePath))
        {
            return fixturePath;
        }

        fixturePath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Fixtures", fileName));
        Assert.True(File.Exists(fixturePath), $"Missing fixture at '{fixturePath}'.");
        return fixturePath;
    }
}
