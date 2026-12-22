using Musically.API.Contracts;

namespace Musically.API.Game.Grains;

/// <summary>
/// Partial class hosting ephemeral Room Chat &amp; Direct-to-Host RPCs so <see cref="RoomGrain"/> stays concise.
/// </summary>
internal sealed partial class RoomGrain
{
    public Task<ChatSendOutcomeDto> SendRoomChatMessageAsync(
        string normalizedPlayerSessionId,
        string messageText,
        ChatChannel channel,
        string connectionId) =>
        CreateChatHandler().SendPlayerMessageAsync(RequireState(), normalizedPlayerSessionId, messageText, channel, connectionId);

    public Task<ChatSendOutcomeDto> SendHostChatMessageAsync(
        Guid hostUserId,
        string hostToken,
        string messageText,
        Guid? recipientPlayerId,
        Guid? replyToMessageId) =>
        CreateChatHandler().SendHostMessageAsync(RequireState(), hostUserId, hostToken, messageText, recipientPlayerId, replyToMessageId);

    public Task<RoomChatMessageDto?> ResolveDirectMessageAsync(
        Guid hostUserId,
        string hostToken,
        Guid messageId,
        bool isResolved) =>
        CreateChatHandler().ResolveDirectMessageAsync(RequireState(), hostUserId, hostToken, messageId, isResolved);

    public Task<RoomChatHistoryDto> GetRoomChatHistoryForHostAsync(Guid hostUserId, string hostToken) =>
        Task.FromResult(CreateChatHandler().GetHistoryForHost(RequireState(), hostUserId, hostToken));

    public Task<RoomChatHistoryDto> GetRoomChatHistoryForPlayerAsync(string normalizedPlayerSessionId) =>
        Task.FromResult(CreateChatHandler().GetHistoryForPlayer(RequireState(), normalizedPlayerSessionId));

    public Task<RoomChatMuteUpdatedDto> SetPlayerChatMuteAsync(
        Guid hostUserId,
        string hostToken,
        Guid playerId,
        bool isMuted) =>
        CreateChatHandler().SetPlayerChatMuteAsync(RequireState(), hostUserId, hostToken, playerId, isMuted);

    private RoomGrainChatHandler CreateChatHandler() =>
        new(_chatBuffer, rounds.Broadcaster, lifecycle.ConnectionBindings, timeProvider);
}
