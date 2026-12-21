using Microsoft.AspNetCore.Authorization;
using Musically.API.Contracts;
using Musically.API.Game.Grains;
using Musically.API.Persistence.Shared;

namespace Musically.API.Hubs;

public sealed partial class GameHub
{
    [Authorize]
    public Task<MatchEventSettingsDto> UpdateMatchSettings(
        string roomCode,
        string hostToken,
        MatchEventSettingsDto matchSettings)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        return grains.GetGrain<IRoomGrain>(code).UpdateMatchSettingsAsync(RequireUserId(), hostToken, matchSettings);
    }

    public Task<RoomTeamDto> CreateTeam(string roomCode, string playerSessionId, string teamName)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string sid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        return grains.GetGrain<IRoomGrain>(code).CreateTeamAsync(sid, teamName);
    }

    public Task<RoomTeamDto> JoinTeam(string roomCode, string playerSessionId, string teamCode)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string sid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        return grains.GetGrain<IRoomGrain>(code).JoinTeamAsync(sid, teamCode);
    }

    public Task<RoomTeamDto> RenameTeam(string roomCode, string playerSessionId, string newTeamName)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string sid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        return grains.GetGrain<IRoomGrain>(code).RenameTeamAsync(sid, newTeamName);
    }

    public Task LeaveTeam(string roomCode, string playerSessionId)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string sid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        return grains.GetGrain<IRoomGrain>(code).LeaveTeamAsync(sid);
    }
}
