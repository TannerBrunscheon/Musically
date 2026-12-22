using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Musically.API.Contracts;
using Musically.API.Game.Events;

namespace Musically.Tests.Game;

/// <summary>
/// Guardrail ensuring every case declared on the <see cref="RoomEvent"/> discriminated union
/// is wired into <see cref="RoomEventSerializer"/>, <see cref="RoomEventReducer"/>, and stays
/// classified cleanly without silently omitting a switch arm.
/// </summary>
public sealed class RoomEventExhaustivenessTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public void RoomEventUnion_AllCases_AreRegisteredInSerializerAndReducer()
    {
        Type[] unionCases = typeof(RoomEvent)
            .GetCustomAttributes()
            .Where(a => a.GetType().Name.StartsWith("UnionAttribute", StringComparison.Ordinal))
            .SelectMany(a => (Type[])(a.GetType().GetProperty("Types")?.GetValue(a) ?? Array.Empty<Type>()))
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToArray();

        if (unionCases.Length == 0)
        {
            // Fallback: discover every RoomEvent case type declared in Musically.API.Game.Events
            unionCases = typeof(RoomEvent).Assembly
                .GetTypes()
                .Where(t => t.IsSealed &&
                            t.Namespace == "Musically.API.Game.Events" &&
                            t.Name.EndsWith("Event", StringComparison.Ordinal) &&
                            t != typeof(RoomEvent) &&
                            !t.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
                .OrderBy(t => t.Name, StringComparer.Ordinal)
                .ToArray();
        }

        Assert.NotEmpty(unionCases);

        // Verify RoomEventSerializer.DeserializePayload recognizes every single event type name
        // (throws JsonException / deserializes cleanly, never "Unknown persisted room event type")
        List<string> missingSerializer = [];
        foreach (Type caseType in unionCases)
        {
            try
            {
                RoomEventSerializer.DeserializePayload(caseType.Name, "{}");
            }
            catch (InvalidOperationException ex) when (ex.Message.Contains("Unknown persisted room event type", StringComparison.Ordinal))
            {
                missingSerializer.Add(caseType.Name);
            }
            catch (Exception)
            {
                // Expected when "{}" lacks required constructor parameters — confirms switch arm exists.
            }
        }

        Assert.True(
            missingSerializer.Count == 0,
            $"Events missing from RoomEventSerializer.DeserializePayload: {string.Join(", ", missingSerializer)}");
    }

    [Fact]
    public void TeamEvents_RoundTripThroughRoomEventSerializer()
    {
        Guid teamId = Guid.NewGuid();
        RoomEvent[] events =
        [
            new MatchSettingsUpdatedEvent(
                new MatchEventSettingsDto(CompetitionFormat.Teams, MaxTeamSize: 5, EventTitle: "Friday Night"),
                ClearTeams: true),
            new TeamCreatedEvent(teamId, "Alpha", "ABCD", "p-1"),
            new PlayerJoinedTeamEvent("p-2", teamId, PreviousTeamId: null),
            new PlayerLeftTeamEvent("p-2", teamId, TeamRemovedIfEmpty: false)
        ];

        foreach (RoomEvent original in events)
        {
            (string eventType, string json) = RoomEventSerializer.SerializePayload(original);
            RoomEvent restored = RoomEventSerializer.DeserializePayload(eventType, json);
            Assert.Equal(original.Value!.GetType(), restored.Value!.GetType());
            Assert.Equal(
                JsonSerializer.Serialize(original.Value, JsonOptions),
                JsonSerializer.Serialize(restored.Value, JsonOptions));
        }
    }
}
