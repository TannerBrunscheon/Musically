using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Teams;
using Musically.API.Hubs;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 3] Grain-internal handler executing Match / Event Settings and ephemeral team turns
/// inside <see cref="RoomGrain"/> and broadcasting compact updates to room participants.
/// </summary>
[EngineLayer(EngineTier.Host, "Orleans RoomGrain team and match settings turn handler")]
internal sealed class RoomGrainTeamHandler(
    RoomBroadcaster broadcaster,
    GameTimeProvider timeProvider)
{
    public async Task<MatchEventSettingsDto> UpdateMatchSettingsAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        MatchEventSettingsDto rawSettings)
    {
        MatchEventSettingsDto updated = TeamDecisions.DecideUpdateMatchSettings(
            state,
            hostUserId,
            hostToken,
            rawSettings,
            timeProvider.GetUtcNow());

        await broadcaster.Room(state.RoomCode).MatchSettingsUpdated(updated);
        IReadOnlyList<RoomTeamDto> teams = TeamDecisions.BuildAllTeamDtos(state);
        await broadcaster.Room(state.RoomCode).RoomTeamsUpdated(teams);
        await BroadcastRosterSnapshotAsync(state);
        return updated;
    }

    public async Task<RoomTeamDto> CreateTeamAsync(
        RoomRuntimeState state,
        string normalizedPlayerSessionId,
        string teamName)
    {
        RoomTeamDto created = TeamDecisions.DecideCreateTeam(
            state,
            normalizedPlayerSessionId,
            teamName,
            timeProvider.GetUtcNow());

        await broadcaster.Room(state.RoomCode).RoomTeamsUpdated(TeamDecisions.BuildAllTeamDtos(state));
        await BroadcastRosterSnapshotAsync(state);
        return created;
    }

    public async Task<RoomTeamDto> JoinTeamAsync(
        RoomRuntimeState state,
        string normalizedPlayerSessionId,
        string teamCode)
    {
        RoomTeamDto joined = TeamDecisions.DecideJoinTeam(
            state,
            normalizedPlayerSessionId,
            teamCode,
            timeProvider.GetUtcNow());

        await broadcaster.Room(state.RoomCode).RoomTeamsUpdated(TeamDecisions.BuildAllTeamDtos(state));
        await BroadcastRosterSnapshotAsync(state);
        return joined;
    }

    public async Task<RoomTeamDto> RenameTeamAsync(
        RoomRuntimeState state,
        string normalizedPlayerSessionId,
        string newTeamName)
    {
        RoomTeamDto renamed = TeamDecisions.DecideRenameTeam(
            state,
            normalizedPlayerSessionId,
            newTeamName,
            timeProvider.GetUtcNow());

        await broadcaster.Room(state.RoomCode).RoomTeamsUpdated(TeamDecisions.BuildAllTeamDtos(state));
        await BroadcastRosterSnapshotAsync(state);
        return renamed;
    }

    public async Task LeaveTeamAsync(
        RoomRuntimeState state,
        string normalizedPlayerSessionId)
    {
        TeamDecisions.DecideLeaveTeam(
            state,
            normalizedPlayerSessionId,
            timeProvider.GetUtcNow());

        await broadcaster.Room(state.RoomCode).RoomTeamsUpdated(TeamDecisions.BuildAllTeamDtos(state));
        await BroadcastRosterSnapshotAsync(state);
    }

    private async Task BroadcastRosterSnapshotAsync(RoomRuntimeState state)
    {
        int activeCount = state.ActiveConnectedPlayerCount();
        IReadOnlyList<PlayerSummaryDto> top = state.BuildTopLeaderboard();
        await broadcaster.HostAndDisplay(state.RoomCode).RoomRosterUpdated(activeCount, top);
    }
}
