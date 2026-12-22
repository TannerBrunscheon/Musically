using Microsoft.AspNetCore.Authorization;
using Musically.API.Contracts;
using Musically.API.Game.Grains;
using Musically.API.Persistence.Shared;

namespace Musically.API.Hubs;

public sealed partial class GameHub
{
    public Task<ChatSendOutcomeDto> SendRoomChatMessage(
        string roomCode,
        string playerSessionId,
        string messageText,
        ChatChannel channel = ChatChannel.Public)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string sid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        return grains.GetGrain<IRoomGrain>(code)
            .SendRoomChatMessageAsync(sid, messageText, channel, Context.ConnectionId);
    }

    [Authorize]
    public Task<ChatSendOutcomeDto> SendHostChatMessage(
        string roomCode,
        string hostToken,
        string messageText,
        Guid? recipientPlayerId = null,
        Guid? replyToMessageId = null)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        return grains.GetGrain<IRoomGrain>(code)
            .SendHostChatMessageAsync(RequireUserId(), hostToken, messageText, recipientPlayerId, replyToMessageId);
    }

    [Authorize]
    public Task<RoomChatMessageDto?> ResolveDirectMessage(
        string roomCode,
        string hostToken,
        Guid messageId,
        bool isResolved = true)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        return grains.GetGrain<IRoomGrain>(code)
            .ResolveDirectMessageAsync(RequireUserId(), hostToken, messageId, isResolved);
    }

    [Authorize]
    public Task<RoomChatHistoryDto> GetHostRoomChatHistory(string roomCode, string hostToken)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        return grains.GetGrain<IRoomGrain>(code)
            .GetRoomChatHistoryForHostAsync(RequireUserId(), hostToken);
    }

    public Task<RoomChatHistoryDto> GetRoomChatHistory(string roomCode, string playerSessionId)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string sid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        return grains.GetGrain<IRoomGrain>(code)
            .GetRoomChatHistoryForPlayerAsync(sid);
    }

    [Authorize]
    public Task<RoomChatMuteUpdatedDto> SetPlayerChatMute(
        string roomCode,
        string hostToken,
        Guid playerId,
        bool isMuted)
    {
        string code = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        return grains.GetGrain<IRoomGrain>(code)
            .SetPlayerChatMuteAsync(RequireUserId(), hostToken, playerId, isMuted);
    }
}
