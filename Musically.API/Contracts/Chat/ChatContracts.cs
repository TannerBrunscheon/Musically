namespace Musically.API.Contracts;

/// <summary>
/// Chat delivery channel inside an active trivia room.
/// </summary>
public enum ChatChannel
{
    Public = 0,
    DirectToHost = 1
}

/// <summary>
/// Live-mutable room chat options edited in the Host Settings tab.
/// </summary>
[GenerateSerializer]
public sealed record ChatOptionsDto(
    [property: Id(0)] bool Enabled = true,
    [property: Id(1)] bool AllowPublicChatDuringActivePlay = true,
    [property: Id(2)] bool GlobalMute = false)
{
    public static ChatOptionsDto Default { get; } = new();
}

/// <summary>
/// Ephemeral room chat message payload (&lt; 1 KB wire size).
/// Never persisted to PostgreSQL or <c>room_events</c>.
/// </summary>
[GenerateSerializer]
public sealed record RoomChatMessageDto(
    [property: Id(0)] Guid MessageId,
    [property: Id(1)] ChatChannel Channel,
    [property: Id(2)] Guid? SenderPlayerId,
    [property: Id(3)] string SenderDisplayName,
    [property: Id(4)] bool IsHost,
    [property: Id(5)] Guid? RecipientPlayerId,
    [property: Id(6)] Guid? ReplyToMessageId,
    [property: Id(7)] string Text,
    [property: Id(8)] DateTimeOffset SentAtUtc,
    [property: Id(9)] bool IsResolved = false);

/// <summary>
/// Caller-scoped chat history pulled on connect/reconnect via <c>GetRoomChatHistory</c>.
/// </summary>
[GenerateSerializer]
public sealed record RoomChatHistoryDto(
    [property: Id(0)] IReadOnlyList<RoomChatMessageDto> PublicMessages,
    [property: Id(1)] IReadOnlyList<RoomChatMessageDto> DirectMessages,
    [property: Id(2)] IReadOnlyList<Guid> MutedPlayerIds,
    [property: Id(3)] bool IsCallerMuted);

/// <summary>
/// Private rejection notice returned only to the sender when a chat message is blocked.
/// </summary>
[GenerateSerializer]
public sealed record ChatMessageRejectedDto(
    [property: Id(0)] ChatChannel Channel,
    [property: Id(1)] string ReasonCode,
    [property: Id(2)] string Message,
    [property: Id(3)] int CooldownMs = 0);

/// <summary>
/// Notification emitted when a player's chat mute state changes.
/// </summary>
[GenerateSerializer]
public sealed record RoomChatMuteUpdatedDto(
    [property: Id(0)] Guid PlayerId,
    [property: Id(1)] bool IsMuted);

/// <summary>
/// Result returned from a room grain chat send attempt.
/// </summary>
[GenerateSerializer]
public sealed record ChatSendOutcomeDto(
    [property: Id(0)] bool Accepted,
    [property: Id(1)] RoomChatMessageDto? Message = null,
    [property: Id(2)] ChatMessageRejectedDto? Rejection = null);
