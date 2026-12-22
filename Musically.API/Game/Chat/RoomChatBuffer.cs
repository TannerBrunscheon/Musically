using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Chat;

/// <summary>
/// [Layer 0] Ephemeral bounded ring buffer for in-room chat messages, rate limits, and per-player mutes.
/// Lives strictly inside <c>RoomGrain</c> memory with zero DB or <c>room_events</c> persistence.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Pure ephemeral room chat buffer, rate limiter & mute state")]
public sealed class RoomChatBuffer
{
    public const int MaxPublicMessages = 100;
    public const int MaxDirectMessages = 50;
    public const int MaxMessageLength = 240;
    public const int PlayerRateLimitMs = 2000;

    private readonly LinkedList<RoomChatMessageDto> _publicMessages = new();
    private readonly LinkedList<RoomChatMessageDto> _directMessages = new();
    private readonly HashSet<Guid> _mutedPlayerIds = [];
    private readonly Dictionary<(Guid PlayerId, ChatChannel Channel), DateTimeOffset> _lastSentByPlayerChannel = [];

    public static string? NormalizeAndValidateText(string? rawText, out ChatMessageRejectedDto? rejection, ChatChannel channel)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            rejection = new ChatMessageRejectedDto(channel, "EmptyMessage", "Message cannot be blank.");
            return null;
        }

        string trimmed = rawText.Trim();
        if (trimmed.Length > MaxMessageLength)
        {
            rejection = new ChatMessageRejectedDto(
                channel,
                "MessageTooLong",
                $"Messages must be {MaxMessageLength} characters or fewer.");
            return null;
        }

        rejection = null;
        return trimmed;
    }

    public bool IsPlayerMuted(Guid playerId) => _mutedPlayerIds.Contains(playerId);

    public bool SetPlayerMuted(Guid playerId, bool isMuted) =>
        isMuted ? _mutedPlayerIds.Add(playerId) : _mutedPlayerIds.Remove(playerId);

    public IReadOnlyList<Guid> GetMutedPlayerIds() => _mutedPlayerIds.ToArray();

    public ChatMessageRejectedDto? CheckRateLimit(Guid playerId, ChatChannel channel, DateTimeOffset nowUtc)
    {
        if (_lastSentByPlayerChannel.TryGetValue((playerId, channel), out DateTimeOffset lastSent))
        {
            double elapsedMs = (nowUtc - lastSent).TotalMilliseconds;
            if (elapsedMs < PlayerRateLimitMs)
            {
                int remainingMs = Math.Max(1, (int)Math.Ceiling(PlayerRateLimitMs - elapsedMs));
                return new ChatMessageRejectedDto(
                    channel,
                    "RateLimited",
                    "You're sending messages too quickly. Please wait a moment.",
                    remainingMs);
            }
        }

        return null;
    }

    public void RecordSentTimestamp(Guid playerId, ChatChannel channel, DateTimeOffset nowUtc) =>
        _lastSentByPlayerChannel[(playerId, channel)] = nowUtc;

    public RoomChatMessageDto AddPublicMessage(RoomChatMessageDto message)
    {
        _publicMessages.AddLast(message);
        while (_publicMessages.Count > MaxPublicMessages)
        {
            _publicMessages.RemoveFirst();
        }

        return message;
    }

    public RoomChatMessageDto AddDirectMessage(RoomChatMessageDto message)
    {
        _directMessages.AddLast(message);
        while (_directMessages.Count > MaxDirectMessages)
        {
            _directMessages.RemoveFirst();
        }

        return message;
    }

    public RoomChatMessageDto? FindDirectMessage(Guid messageId)
    {
        foreach (RoomChatMessageDto msg in _directMessages)
        {
            if (msg.MessageId == messageId)
            {
                return msg;
            }
        }

        return null;
    }

    public RoomChatMessageDto? SetDirectMessageResolved(Guid messageId, bool isResolved)
    {
        LinkedListNode<RoomChatMessageDto>? node = _directMessages.First;
        while (node is not null)
        {
            if (node.Value.MessageId == messageId)
            {
                RoomChatMessageDto updated = node.Value with { IsResolved = isResolved };
                node.Value = updated;
                return updated;
            }

            node = node.Next;
        }

        return null;
    }

    public RoomChatHistoryDto BuildHistoryForHost() =>
        new(
            _publicMessages.ToArray(),
            _directMessages.ToArray(),
            _mutedPlayerIds.ToArray(),
            IsCallerMuted: false);

    public RoomChatHistoryDto BuildHistoryForPlayer(Guid playerId)
    {
        List<RoomChatMessageDto> ownDirect = [];
        foreach (RoomChatMessageDto msg in _directMessages)
        {
            if (msg.SenderPlayerId == playerId || msg.RecipientPlayerId == playerId)
            {
                ownDirect.Add(msg);
            }
        }

        return new RoomChatHistoryDto(
            _publicMessages.ToArray(),
            ownDirect,
            MutedPlayerIds: [],
            IsCallerMuted: _mutedPlayerIds.Contains(playerId));
    }

    public void Clear()
    {
        _publicMessages.Clear();
        _directMessages.Clear();
        _mutedPlayerIds.Clear();
        _lastSentByPlayerChannel.Clear();
    }
}
