using Musically.API.Contracts;

namespace Musically.API.Game.Grains;

/// <summary>
/// Partial class hosting Match / Event Settings and Teams Mode RPCs so <see cref="RoomGrain"/>
/// stays within the 500-line ceiling.
/// </summary>
internal sealed partial class RoomGrain
{
    public async Task<MatchEventSettingsDto> UpdateMatchSettingsAsync(
        Guid hostUserId,
        string hostToken,
        MatchEventSettingsDto matchSettings)
    {
        RoomGrainTeamHandler handler = new(rounds.Broadcaster, timeProvider);
        return await handler.UpdateMatchSettingsAsync(RequireState(), hostUserId, hostToken, matchSettings);
    }

    public async Task<RoomTeamDto> CreateTeamAsync(string normalizedPlayerSessionId, string teamName)
    {
        RoomGrainTeamHandler handler = new(rounds.Broadcaster, timeProvider);
        return await handler.CreateTeamAsync(RequireState(), normalizedPlayerSessionId, teamName);
    }

    public async Task<RoomTeamDto> JoinTeamAsync(string normalizedPlayerSessionId, string teamCode)
    {
        RoomGrainTeamHandler handler = new(rounds.Broadcaster, timeProvider);
        return await handler.JoinTeamAsync(RequireState(), normalizedPlayerSessionId, teamCode);
    }

    public async Task<RoomTeamDto> RenameTeamAsync(string normalizedPlayerSessionId, string newTeamName)
    {
        RoomGrainTeamHandler handler = new(rounds.Broadcaster, timeProvider);
        return await handler.RenameTeamAsync(RequireState(), normalizedPlayerSessionId, newTeamName);
    }

    public async Task LeaveTeamAsync(string normalizedPlayerSessionId)
    {
        RoomGrainTeamHandler handler = new(rounds.Broadcaster, timeProvider);
        await handler.LeaveTeamAsync(RequireState(), normalizedPlayerSessionId);
    }
}
