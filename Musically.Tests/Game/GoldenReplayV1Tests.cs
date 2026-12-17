using System.Text.Json;
using Musically.API.Contracts;
using Musically.API.Contracts.Replay;
using Musically.API.Game;
using Musically.API.Game.Events;

namespace Musically.Tests.Game;

public sealed class GoldenReplayV1Tests
{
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
}
