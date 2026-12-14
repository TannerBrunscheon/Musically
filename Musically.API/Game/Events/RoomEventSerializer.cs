using System.Text.Json;
using System.Text.Json.Serialization;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Versioned System.Text.Json codec for persisting and reconstructing causal <see cref="RoomEvent"/> payloads.
/// Redacts ephemeral plaintext display tokens before writing to durable JSONB storage.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Versioned JSONB RoomEvent codec")]
public static class RoomEventSerializer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static (string EventType, string PayloadJson) SerializePayload(RoomEvent payload)
    {
        return payload.Value switch
        {
            RoomCreatedEvent created => (nameof(RoomCreatedEvent), JsonSerializer.Serialize(created with { DisplayToken = null }, JsonOptions)),
            HostJoinedEvent e => (nameof(HostJoinedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            HostTokenRecoveredEvent e => (nameof(HostTokenRecoveredEvent), JsonSerializer.Serialize(e, JsonOptions)),
            DisplayTokenRotatedEvent rotated => (nameof(DisplayTokenRotatedEvent), JsonSerializer.Serialize(rotated with { PlainDisplayToken = null }, JsonOptions)),
            DisplayJoinedEvent e => (nameof(DisplayJoinedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            PlayerJoinedEvent e => (nameof(PlayerJoinedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            PlayerClaimedEvent e => (nameof(PlayerClaimedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            PlayerDisconnectedEvent e => (nameof(PlayerDisconnectedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            HostOrDisplayDisconnectedEvent e => (nameof(HostOrDisplayDisconnectedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            GameFinishedEvent e => (nameof(GameFinishedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RoundStartedEvent e => (nameof(RoundStartedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            PlaybackStartedEvent e => (nameof(PlaybackStartedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            CharRevealedEvent e => (nameof(CharRevealedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            GuessRejectedEvent e => (nameof(GuessRejectedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            PartSolvedEvent e => (nameof(PartSolvedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            PlaybackPausedEvent e => (nameof(PlaybackPausedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            PlaybackResumedEvent e => (nameof(PlaybackResumedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            PlaybackDriftAdjustedEvent e => (nameof(PlaybackDriftAdjustedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RoundCompletedEvent e => (nameof(RoundCompletedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            ScoreboardRevealCompletedEvent e => (nameof(ScoreboardRevealCompletedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            SummaryAutoAdvanceStartedEvent e => (nameof(SummaryAutoAdvanceStartedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            SummaryAutoAdvanceResetEvent e => (nameof(SummaryAutoAdvanceResetEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RoomOptionsUpdatedEvent e => (nameof(RoomOptionsUpdatedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            ScoreAdjustedEvent e => (nameof(ScoreAdjustedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            PlayerKickedEvent e => (nameof(PlayerKickedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RoundQueueUpdatedEvent e => (nameof(RoundQueueUpdatedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RoundPlaylistUpdatedEvent e => (nameof(RoundPlaylistUpdatedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            QueueShrunkSummaryCompletedEvent e => (nameof(QueueShrunkSummaryCompletedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            _ => throw new InvalidOperationException($"Unsupported room event type '{payload.Value?.GetType().Name}'.")
        };
    }

    public static RoomEvent DeserializePayload(string eventType, string payloadJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadJson);

        return eventType switch
        {
            nameof(RoomCreatedEvent) => Deserialize<RoomCreatedEvent>(payloadJson),
            nameof(HostJoinedEvent) => Deserialize<HostJoinedEvent>(payloadJson),
            nameof(HostTokenRecoveredEvent) => Deserialize<HostTokenRecoveredEvent>(payloadJson),
            nameof(DisplayTokenRotatedEvent) => Deserialize<DisplayTokenRotatedEvent>(payloadJson),
            nameof(DisplayJoinedEvent) => Deserialize<DisplayJoinedEvent>(payloadJson),
            nameof(PlayerJoinedEvent) => Deserialize<PlayerJoinedEvent>(payloadJson),
            nameof(PlayerClaimedEvent) => Deserialize<PlayerClaimedEvent>(payloadJson),
            nameof(PlayerDisconnectedEvent) => Deserialize<PlayerDisconnectedEvent>(payloadJson),
            nameof(HostOrDisplayDisconnectedEvent) => Deserialize<HostOrDisplayDisconnectedEvent>(payloadJson),
            nameof(GameFinishedEvent) => Deserialize<GameFinishedEvent>(payloadJson),
            nameof(RoundStartedEvent) => Deserialize<RoundStartedEvent>(payloadJson),
            nameof(PlaybackStartedEvent) => Deserialize<PlaybackStartedEvent>(payloadJson),
            nameof(CharRevealedEvent) => Deserialize<CharRevealedEvent>(payloadJson),
            nameof(GuessRejectedEvent) => Deserialize<GuessRejectedEvent>(payloadJson),
            nameof(PartSolvedEvent) => Deserialize<PartSolvedEvent>(payloadJson),
            nameof(PlaybackPausedEvent) => Deserialize<PlaybackPausedEvent>(payloadJson),
            nameof(PlaybackResumedEvent) => Deserialize<PlaybackResumedEvent>(payloadJson),
            nameof(PlaybackDriftAdjustedEvent) => Deserialize<PlaybackDriftAdjustedEvent>(payloadJson),
            nameof(RoundCompletedEvent) => Deserialize<RoundCompletedEvent>(payloadJson),
            nameof(ScoreboardRevealCompletedEvent) => Deserialize<ScoreboardRevealCompletedEvent>(payloadJson),
            nameof(SummaryAutoAdvanceStartedEvent) => Deserialize<SummaryAutoAdvanceStartedEvent>(payloadJson),
            nameof(SummaryAutoAdvanceResetEvent) => Deserialize<SummaryAutoAdvanceResetEvent>(payloadJson),
            nameof(RoomOptionsUpdatedEvent) => Deserialize<RoomOptionsUpdatedEvent>(payloadJson),
            nameof(ScoreAdjustedEvent) => Deserialize<ScoreAdjustedEvent>(payloadJson),
            nameof(PlayerKickedEvent) => Deserialize<PlayerKickedEvent>(payloadJson),
            nameof(RoundQueueUpdatedEvent) => Deserialize<RoundQueueUpdatedEvent>(payloadJson),
            nameof(RoundPlaylistUpdatedEvent) => Deserialize<RoundPlaylistUpdatedEvent>(payloadJson),
            nameof(QueueShrunkSummaryCompletedEvent) => Deserialize<QueueShrunkSummaryCompletedEvent>(payloadJson),
            _ => throw new InvalidOperationException($"Unknown persisted room event type '{eventType}'.")
        };
    }

    private static T Deserialize<T>(string json) where T : class =>
        JsonSerializer.Deserialize<T>(json, JsonOptions)
        ?? throw new InvalidOperationException($"Failed to deserialize persisted payload of type '{typeof(T).Name}'.");
}
