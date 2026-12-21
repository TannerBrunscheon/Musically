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
            PlayerPassedEvent e => (nameof(PlayerPassedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            PlaybackPausedEvent e => (nameof(PlaybackPausedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            PlaybackResumedEvent e => (nameof(PlaybackResumedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            PlaybackDriftAdjustedEvent e => (nameof(PlaybackDriftAdjustedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RoundCompletedEvent e => (nameof(RoundCompletedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            ScoreboardRevealStepAdvancedEvent e => (nameof(ScoreboardRevealStepAdvancedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            ScoreboardRevealCompletedEvent e => (nameof(ScoreboardRevealCompletedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            SummaryAutoAdvanceStartedEvent e => (nameof(SummaryAutoAdvanceStartedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            SummaryAutoAdvanceResetEvent e => (nameof(SummaryAutoAdvanceResetEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RoomOptionsUpdatedEvent e => (nameof(RoomOptionsUpdatedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            ScoreAdjustedEvent e => (nameof(ScoreAdjustedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            PlayerKickedEvent e => (nameof(PlayerKickedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RoundQueueUpdatedEvent e => (nameof(RoundQueueUpdatedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RoundPlaylistUpdatedEvent e => (nameof(RoundPlaylistUpdatedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            QueueShrunkSummaryCompletedEvent e => (nameof(QueueShrunkSummaryCompletedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RoundPlanAddedEvent e => (nameof(RoundPlanAddedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RoundPlanRemovedEvent e => (nameof(RoundPlanRemovedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            StageJoinQrOverlaySetEvent e => (nameof(StageJoinQrOverlaySetEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RaffleTicketsMintedEvent e => (nameof(RaffleTicketsMintedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RaffleDrawStartedEvent e => (nameof(RaffleDrawStartedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RaffleDrawWinnerRevealedEvent e => (nameof(RaffleDrawWinnerRevealedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RaffleTicketClaimedEvent e => (nameof(RaffleTicketClaimedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RaffleDrawResolvedEvent e => (nameof(RaffleDrawResolvedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            RaffleDrawVoidedEvent e => (nameof(RaffleDrawVoidedEvent), JsonSerializer.Serialize(e, JsonOptions)),
            _ => throw new InvalidOperationException($"Unsupported room event type '{payload.Value?.GetType().Name}'.")
        };
    }

    public static RoomEvent DeserializePayload(
        string eventType,
        string payloadJson,
        int schemaVersion = RoomEventEnvelope.CurrentSchemaVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadJson);

        string upgradedJson = UpgradePayload(schemaVersion, eventType, payloadJson);

        return eventType switch
        {
            nameof(RoomCreatedEvent) => Deserialize<RoomCreatedEvent>(upgradedJson),
            nameof(HostJoinedEvent) => Deserialize<HostJoinedEvent>(upgradedJson),
            nameof(HostTokenRecoveredEvent) => Deserialize<HostTokenRecoveredEvent>(upgradedJson),
            nameof(DisplayTokenRotatedEvent) => Deserialize<DisplayTokenRotatedEvent>(upgradedJson),
            nameof(DisplayJoinedEvent) => Deserialize<DisplayJoinedEvent>(upgradedJson),
            nameof(PlayerJoinedEvent) => Deserialize<PlayerJoinedEvent>(upgradedJson),
            nameof(PlayerClaimedEvent) => Deserialize<PlayerClaimedEvent>(upgradedJson),
            nameof(PlayerDisconnectedEvent) => Deserialize<PlayerDisconnectedEvent>(upgradedJson),
            nameof(HostOrDisplayDisconnectedEvent) => Deserialize<HostOrDisplayDisconnectedEvent>(upgradedJson),
            nameof(GameFinishedEvent) => Deserialize<GameFinishedEvent>(upgradedJson),
            nameof(RoundStartedEvent) => Deserialize<RoundStartedEvent>(upgradedJson),
            nameof(PlaybackStartedEvent) => Deserialize<PlaybackStartedEvent>(upgradedJson),
            nameof(CharRevealedEvent) => Deserialize<CharRevealedEvent>(upgradedJson),
            nameof(GuessRejectedEvent) => Deserialize<GuessRejectedEvent>(upgradedJson),
            nameof(PartSolvedEvent) => Deserialize<PartSolvedEvent>(upgradedJson),
            nameof(PlayerPassedEvent) => Deserialize<PlayerPassedEvent>(upgradedJson),
            nameof(PlaybackPausedEvent) => Deserialize<PlaybackPausedEvent>(upgradedJson),
            nameof(PlaybackResumedEvent) => Deserialize<PlaybackResumedEvent>(upgradedJson),
            nameof(PlaybackDriftAdjustedEvent) => Deserialize<PlaybackDriftAdjustedEvent>(upgradedJson),
            nameof(RoundCompletedEvent) => Deserialize<RoundCompletedEvent>(upgradedJson),
            nameof(ScoreboardRevealStepAdvancedEvent) => Deserialize<ScoreboardRevealStepAdvancedEvent>(upgradedJson),
            nameof(ScoreboardRevealCompletedEvent) => Deserialize<ScoreboardRevealCompletedEvent>(upgradedJson),
            nameof(SummaryAutoAdvanceStartedEvent) => Deserialize<SummaryAutoAdvanceStartedEvent>(upgradedJson),
            nameof(SummaryAutoAdvanceResetEvent) => Deserialize<SummaryAutoAdvanceResetEvent>(upgradedJson),
            nameof(RoomOptionsUpdatedEvent) => Deserialize<RoomOptionsUpdatedEvent>(upgradedJson),
            nameof(ScoreAdjustedEvent) => Deserialize<ScoreAdjustedEvent>(upgradedJson),
            nameof(PlayerKickedEvent) => Deserialize<PlayerKickedEvent>(upgradedJson),
            nameof(RoundQueueUpdatedEvent) => Deserialize<RoundQueueUpdatedEvent>(upgradedJson),
            nameof(RoundPlaylistUpdatedEvent) => Deserialize<RoundPlaylistUpdatedEvent>(upgradedJson),
            nameof(QueueShrunkSummaryCompletedEvent) => Deserialize<QueueShrunkSummaryCompletedEvent>(upgradedJson),
            nameof(RoundPlanAddedEvent) => Deserialize<RoundPlanAddedEvent>(upgradedJson),
            nameof(RoundPlanRemovedEvent) => Deserialize<RoundPlanRemovedEvent>(upgradedJson),
            nameof(StageJoinQrOverlaySetEvent) => Deserialize<StageJoinQrOverlaySetEvent>(upgradedJson),
            nameof(RaffleTicketsMintedEvent) => Deserialize<RaffleTicketsMintedEvent>(upgradedJson),
            nameof(RaffleDrawStartedEvent) => Deserialize<RaffleDrawStartedEvent>(upgradedJson),
            nameof(RaffleDrawWinnerRevealedEvent) => Deserialize<RaffleDrawWinnerRevealedEvent>(upgradedJson),
            nameof(RaffleTicketClaimedEvent) => Deserialize<RaffleTicketClaimedEvent>(upgradedJson),
            nameof(RaffleDrawResolvedEvent) => Deserialize<RaffleDrawResolvedEvent>(upgradedJson),
            nameof(RaffleDrawVoidedEvent) => Deserialize<RaffleDrawVoidedEvent>(upgradedJson),
            _ => throw new InvalidOperationException($"Unknown persisted room event type '{eventType}'.")
        };
    }

    internal static string UpgradePayload(int schemaVersion, string eventType, string payloadJson)
    {
        if (schemaVersion < 1 || schemaVersion > RoomEventEnvelope.CurrentSchemaVersion)
        {
            throw new NotSupportedException(
                $"Unsupported room event schema version '{schemaVersion}' for event '{eventType}'. Current version is '{RoomEventEnvelope.CurrentSchemaVersion}'.");
        }

        string currentJson = payloadJson;
        for (int version = schemaVersion; version < RoomEventEnvelope.CurrentSchemaVersion; version++)
        {
            currentJson = version switch
            {
                _ => throw new NotSupportedException(
                    $"Missing event upcaster from schema v{version} to v{version + 1} for '{eventType}'.")
            };
        }

        return currentJson;
    }

    private static T Deserialize<T>(string json) where T : class =>
        JsonSerializer.Deserialize<T>(json, JsonOptions)
        ?? throw new InvalidOperationException($"Failed to deserialize persisted payload of type '{typeof(T).Name}'.");
}
