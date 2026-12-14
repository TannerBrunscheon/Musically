using System.Collections.Concurrent;
using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Security;

namespace Musically.API.Game.Stage;

/// <summary>
/// [Layer 3] Outcome returned when the existing Stage display token remains valid.
/// </summary>
[EngineLayer(EngineTier.Feature)]
public sealed record ExistingDisplayTokenValid(DisplayTokenResultDto Result);

/// <summary>
/// [Layer 3] Outcome returned when the Stage display token is newly generated or rotated.
/// </summary>
[EngineLayer(EngineTier.Feature)]
public sealed record RotatedDisplayToken(
    string RoomCode,
    DisplayTokenResultDto Result,
    string NewHashToPersist,
    string[] RevokedConnectionIds);

/// <summary>
/// [Layer 3] Discriminated union representing display token retrieval or rotation outcomes.
/// </summary>
[EngineLayer(EngineTier.Feature)]
public union DisplayTokenOutcome(ExistingDisplayTokenValid, RotatedDisplayToken);

/// <summary>
/// [Layer 3] Pure decision rules for Stage display token validation and rotation.
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure Stage display token decisions")]
internal static class StageDisplayDecisions
{
    public static DisplayTokenOutcome DecideGetOrRotateDisplayToken(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        bool forceRotate,
        ConcurrentDictionary<string, ConnectionBinding> connections,
        DateTimeOffset? nowUtc = null)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        if (!forceRotate &&
            !string.IsNullOrWhiteSpace(state.DisplayToken) &&
            SecurityGuards.VerifyHostToken(state.DisplayToken, state.DisplayTokenHash))
        {
            return new ExistingDisplayTokenValid(new DisplayTokenResultDto(state.RoomCode, state.DisplayToken));
        }

        string activeToken = SecurityGuards.GenerateHostToken();
        string nextHash = SecurityGuards.HashHostToken(activeToken);
        state.RecordAndApplyEvent(
            new DisplayTokenRotatedEvent(activeToken, nextHash),
            nowUtc ?? DateTimeOffset.UtcNow);

        string[] revokedConnectionIds = [];
        if (state.DisplayConnectionIds.Count > 0)
        {
            revokedConnectionIds = state.DisplayConnectionIds.ToArray();
            state.DisplayConnectionIds.Clear();
            foreach (string revokedId in revokedConnectionIds)
            {
                connections.TryRemove(revokedId, out _);
            }
        }

        return new RotatedDisplayToken(
            state.RoomCode,
            new DisplayTokenResultDto(state.RoomCode, activeToken),
            nextHash,
            revokedConnectionIds);
    }

    public static RoomSyncSnapshotDto DecideJoinDisplay(
        RoomRuntimeState state,
        string displayToken,
        string connectionId,
        DateTimeOffset nowUtc,
        IReadOnlyList<PlayerSummaryDto>? fallbackTopPlayers,
        ConcurrentDictionary<string, ConnectionBinding> connections)
    {
        if (!SecurityGuards.VerifyHostToken(displayToken, state.DisplayTokenHash))
        {
            throw new InvalidOperationException("Invalid or revoked stage display link.");
        }

        state.RecordAndApplyEvent(new DisplayJoinedEvent(), nowUtc);
        state.DisplayConnectionIds.Add(connectionId);
        connections[connectionId] = new ConnectionBinding(state.RoomCode, ConnectionRole.Display, PlayerSessionId: null);
        return state.BuildSyncSnapshot(
            callerPlayerSessionId: null,
            includeHostPlayback: false,
            nowUtc: nowUtc,
            fallbackTopPlayers: fallbackTopPlayers);
    }
}
