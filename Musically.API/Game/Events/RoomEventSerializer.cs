using System.Text.Json;
using System.Text.Json.Serialization;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Versioned System.Text.Json codec for persisting and reconstructing causal <see cref="RoomEvent"/> payloads.
/// Uses a single descriptor table so serialize and deserialize cannot drift apart.
/// Redacts ephemeral plaintext display tokens before writing to durable JSONB storage.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Versioned JSONB RoomEvent codec")]
public static class RoomEventSerializer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    private sealed record EventCodecDescriptor(
        string EventType,
        Type PayloadType,
        Func<object, string> Serialize,
        Func<string, RoomEvent> Deserialize);

    private static readonly EventCodecDescriptor[] Descriptors =
    [
        Create<RoomCreatedEvent>(e => e, e => e with { DisplayToken = null }),
        Create<HostJoinedEvent>(e => e),
        Create<HostTokenRecoveredEvent>(e => e),
        Create<DisplayTokenRotatedEvent>(e => e, e => e with { PlainDisplayToken = null }),
        Create<DisplayJoinedEvent>(e => e),
        Create<PlayerJoinedEvent>(e => e),
        Create<PlayerClaimedEvent>(e => e),
        Create<PlayerDisconnectedEvent>(e => e),
        Create<HostOrDisplayDisconnectedEvent>(e => e),
        Create<GameFinishedEvent>(e => e),
        Create<RoundStartedEvent>(e => e),
        Create<PlaybackStartedEvent>(e => e),
        Create<CharRevealedEvent>(e => e),
        Create<GuessRejectedEvent>(e => e),
        Create<PartSolvedEvent>(e => e),
        Create<PlayerPassedEvent>(e => e),
        Create<PlaybackPausedEvent>(e => e),
        Create<PlaybackResumedEvent>(e => e),
        Create<PlaybackDriftAdjustedEvent>(e => e),
        Create<RoundCompletedEvent>(e => e),
        Create<ScoreboardRevealStepAdvancedEvent>(e => e),
        Create<ScoreboardRevealCompletedEvent>(e => e),
        Create<SummaryAutoAdvanceStartedEvent>(e => e),
        Create<SummaryAutoAdvanceResetEvent>(e => e),
        Create<RoomOptionsUpdatedEvent>(e => e),
        Create<ScoreAdjustedEvent>(e => e),
        Create<PlayerKickedEvent>(e => e),
        Create<RoundQueueUpdatedEvent>(e => e),
        Create<RoundPlaylistUpdatedEvent>(e => e),
        Create<QueueShrunkSummaryCompletedEvent>(e => e),
        Create<RoundPlanAddedEvent>(e => e),
        Create<RoundPlanRemovedEvent>(e => e),
        Create<StageJoinQrOverlaySetEvent>(e => e),
        Create<RaffleTicketsMintedEvent>(e => e),
        Create<RaffleDrawStartedEvent>(e => e),
        Create<RaffleDrawWinnerRevealedEvent>(e => e),
        Create<RaffleTicketClaimedEvent>(e => e),
        Create<RaffleDrawResolvedEvent>(e => e),
        Create<RaffleDrawVoidedEvent>(e => e),
        Create<MatchSettingsUpdatedEvent>(e => e),
        Create<TeamCreatedEvent>(e => e),
        Create<PlayerJoinedTeamEvent>(e => e),
        Create<PlayerLeftTeamEvent>(e => e),
        Create<TeamRenamedEvent>(e => e),
        Create<RoundThemeConfigUpdatedEvent>(e => e),
        Create<RoundSongDurationUpdatedEvent>(e => e),
        Create<ThemeGuessSubmittedEvent>(e => e),
        Create<ThemeWinnerSelectedEvent>(e => e),
        Create<ThemeWinnerUnselectedEvent>(e => e)
    ];

    private static readonly Dictionary<Type, EventCodecDescriptor> ByType =
        Descriptors.ToDictionary(d => d.PayloadType);

    private static readonly Dictionary<string, EventCodecDescriptor> ByName =
        Descriptors.ToDictionary(d => d.EventType, StringComparer.Ordinal);

    public static IReadOnlyCollection<string> RegisteredEventTypes => ByName.Keys;

    public static (string EventType, string PayloadJson) SerializePayload(RoomEvent payload)
    {
        if (payload.Value is null || !ByType.TryGetValue(payload.Value.GetType(), out EventCodecDescriptor? descriptor))
        {
            throw new InvalidOperationException($"Unsupported room event type '{payload.Value?.GetType().Name}'.");
        }

        return (descriptor.EventType, descriptor.Serialize(payload.Value));
    }

    public static RoomEvent DeserializePayload(
        string eventType,
        string payloadJson,
        int schemaVersion = RoomEventEnvelope.CurrentSchemaVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eventType);
        ArgumentException.ThrowIfNullOrWhiteSpace(payloadJson);

        string upgradedJson = UpgradePayload(schemaVersion, eventType, payloadJson);
        if (!ByName.TryGetValue(eventType, out EventCodecDescriptor? descriptor))
        {
            throw new InvalidOperationException($"Unknown persisted room event type '{eventType}'.");
        }

        return descriptor.Deserialize(upgradedJson);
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

    private static EventCodecDescriptor Create<T>(Func<T, RoomEvent> wrap, Func<T, T>? redact = null)
        where T : class =>
        new(
            typeof(T).Name,
            typeof(T),
            obj =>
            {
                T typed = (T)obj;
                T sanitized = redact is not null ? redact(typed) : typed;
                return JsonSerializer.Serialize(sanitized, JsonOptions);
            },
            json =>
            {
                T? value = JsonSerializer.Deserialize<T>(json, JsonOptions);
                return value is null
                    ? throw new InvalidOperationException($"Failed to deserialize room event payload as '{typeof(T).Name}'.")
                    : wrap(value);
            });
}
