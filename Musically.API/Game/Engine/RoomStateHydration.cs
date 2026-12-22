using Musically.API.Contracts;
using Musically.API.Game.Events;

namespace Musically.API.Game.Engine;

/// <summary>
/// [Layer 0] Shared lock-free helpers for host-binding <see cref="RoomRuntimeState"/> instances inside grain turns.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
internal static class RoomStateHydration
{
    public static RoomSyncSnapshotDto BindJoinedHost(
        RoomRuntimeState state,
        Guid callerUserId,
        string hostTokenHash,
        string connectionId,
        DateTimeOffset nowUtc,
        bool isRecovery = false)
    {
        RoomEvent evt = isRecovery
            ? new HostTokenRecoveredEvent(callerUserId, hostTokenHash)
            : new HostJoinedEvent(callerUserId, hostTokenHash);
        state.RecordAndApplyEvent(evt, nowUtc);
        state.HostConnectionIds.Add(connectionId);

        return state.BuildSyncSnapshot(
            callerPlayerSessionId: null,
            includeHostPlayback: true,
            nowUtc: nowUtc);
    }
}
