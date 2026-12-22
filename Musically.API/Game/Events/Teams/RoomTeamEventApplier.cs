using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

/// <summary>
/// [Layer 0] Deterministic state-transition appliers for team lifecycle and Match / Event Settings events.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Deterministic team lifecycle event appliers")]
internal static class RoomTeamEventApplier
{
    public static void ApplyMatchSettingsUpdated(RoomRuntimeState state, MatchSettingsUpdatedEvent evt)
    {
        state.MatchSettings = evt.MatchSettings;
        if (evt.ClearTeams)
        {
            foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
            {
                player.TeamId = null;
            }

            state.TeamsById.Clear();
            state.TeamIdByCode.Clear();
        }
    }

    public static void ApplyTeamCreated(RoomRuntimeState state, RoomEventEnvelope env, TeamCreatedEvent evt)
    {
        RoomTeamState team = new()
        {
            TeamId = evt.TeamId,
            Name = evt.Name,
            TeamCode = evt.TeamCode,
            CreatedAtUtc = env.OccurredAtUtc
        };

        state.TeamsById[team.TeamId] = team;
        state.TeamIdByCode[team.TeamCode] = team.TeamId;

        if (state.PlayersBySessionId.TryGetValue(evt.CreatorPlayerSessionId, out RoomPlayerState? creator))
        {
            Guid? previousTeamId = creator.TeamId;
            creator.TeamId = team.TeamId;
            if (previousTeamId.HasValue && previousTeamId.Value != team.TeamId)
            {
                RemoveTeamIfEmpty(state, previousTeamId.Value);
            }
        }
    }

    public static void ApplyPlayerJoinedTeam(RoomRuntimeState state, PlayerJoinedTeamEvent evt)
    {
        if (!state.TeamsById.ContainsKey(evt.TeamId))
        {
            return;
        }

        if (state.PlayersBySessionId.TryGetValue(evt.PlayerSessionId, out RoomPlayerState? player))
        {
            Guid? previousTeamId = player.TeamId ?? evt.PreviousTeamId;
            player.TeamId = evt.TeamId;
            if (previousTeamId.HasValue && previousTeamId.Value != evt.TeamId)
            {
                RemoveTeamIfEmpty(state, previousTeamId.Value);
            }
        }
    }

    public static void ApplyPlayerLeftTeam(RoomRuntimeState state, PlayerLeftTeamEvent evt)
    {
        if (state.PlayersBySessionId.TryGetValue(evt.PlayerSessionId, out RoomPlayerState? player) &&
            player.TeamId == evt.PreviousTeamId)
        {
            player.TeamId = null;
        }

        if (evt.TeamRemovedIfEmpty)
        {
            RemoveTeamIfEmpty(state, evt.PreviousTeamId);
        }
    }

    public static void ApplyTeamRenamed(RoomRuntimeState state, TeamRenamedEvent evt)
    {
        if (state.TeamsById.TryGetValue(evt.TeamId, out RoomTeamState? team))
        {
            team.Name = evt.NewName;
        }
    }

    private static void RemoveTeamIfEmpty(RoomRuntimeState state, Guid teamId)
    {
        if (!state.TeamsById.TryGetValue(teamId, out RoomTeamState? team))
        {
            return;
        }

        bool hasMembers = state.PlayersBySessionId.Values.Any(p => p.TeamId == teamId);
        if (!hasMembers)
        {
            state.TeamsById.Remove(teamId);
            state.TeamIdByCode.Remove(team.TeamCode);
        }
    }
}
