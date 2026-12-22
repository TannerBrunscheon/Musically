using Musically.API.Contracts;
using Musically.API.Game.Chat;
using Xunit;

namespace Musically.Tests;

public sealed class RoomChatBufferTests
{
    [Fact]
    public void NormalizeAndValidateText_RejectsBlankAndOversizedMessages()
    {
        Assert.Null(RoomChatBuffer.NormalizeAndValidateText("   ", out ChatMessageRejectedDto? blank, ChatChannel.Public));
        Assert.Equal("EmptyMessage", blank?.ReasonCode);

        string tooLong = new('a', RoomChatBuffer.MaxMessageLength + 1);
        Assert.Null(RoomChatBuffer.NormalizeAndValidateText(tooLong, out ChatMessageRejectedDto? over, ChatChannel.Public));
        Assert.Equal("MessageTooLong", over?.ReasonCode);

        string? valid = RoomChatBuffer.NormalizeAndValidateText("  hello room  ", out ChatMessageRejectedDto? ok, ChatChannel.Public);
        Assert.Equal("hello room", valid);
        Assert.Null(ok);
    }

    [Fact]
    public void RingBuffers_EvictOldestBeyondCapacity()
    {
        RoomChatBuffer buffer = new();
        DateTimeOffset start = DateTimeOffset.UtcNow;

        for (int i = 0; i < RoomChatBuffer.MaxPublicMessages + 5; i++)
        {
            buffer.AddPublicMessage(NewMessage(ChatChannel.Public, Guid.NewGuid(), $"pub-{i}", start.AddSeconds(i)));
        }

        for (int i = 0; i < RoomChatBuffer.MaxDirectMessages + 5; i++)
        {
            buffer.AddDirectMessage(NewMessage(ChatChannel.DirectToHost, Guid.NewGuid(), $"dir-{i}", start.AddSeconds(i)));
        }

        RoomChatHistoryDto hostHistory = buffer.BuildHistoryForHost();
        Assert.Equal(RoomChatBuffer.MaxPublicMessages, hostHistory.PublicMessages.Count);
        Assert.Equal("pub-5", hostHistory.PublicMessages[0].Text);
        Assert.Equal(RoomChatBuffer.MaxDirectMessages, hostHistory.DirectMessages.Count);
        Assert.Equal("dir-5", hostHistory.DirectMessages[0].Text);
    }

    [Fact]
    public void RateLimit_AppliesPerPlayerPerChannel()
    {
        RoomChatBuffer buffer = new();
        Guid playerId = Guid.NewGuid();
        DateTimeOffset t0 = DateTimeOffset.UtcNow;

        buffer.RecordSentTimestamp(playerId, ChatChannel.Public, t0);

        Assert.NotNull(buffer.CheckRateLimit(playerId, ChatChannel.Public, t0.AddMilliseconds(500)));
        Assert.Null(buffer.CheckRateLimit(playerId, ChatChannel.DirectToHost, t0.AddMilliseconds(500)));
        Assert.Null(buffer.CheckRateLimit(playerId, ChatChannel.Public, t0.AddMilliseconds(RoomChatBuffer.PlayerRateLimitMs)));
    }

    [Fact]
    public void BuildHistoryForPlayer_IncludesOnlyOwnDirectThreadAndHostReplies()
    {
        RoomChatBuffer buffer = new();
        Guid playerA = Guid.NewGuid();
        Guid playerB = Guid.NewGuid();
        DateTimeOffset t0 = DateTimeOffset.UtcNow;

        buffer.AddPublicMessage(NewMessage(ChatChannel.Public, playerA, "public hi", t0));
        RoomChatMessageDto dmA = buffer.AddDirectMessage(NewMessage(ChatChannel.DirectToHost, playerA, "speaker quiet", t0));
        buffer.AddDirectMessage(new RoomChatMessageDto(
            Guid.NewGuid(), ChatChannel.DirectToHost, null, "Host", true, playerA, dmA.MessageId, "turning it up", t0.AddSeconds(1)));
        buffer.AddDirectMessage(NewMessage(ChatChannel.DirectToHost, playerB, "private from B", t0.AddSeconds(2)));

        RoomChatHistoryDto historyA = buffer.BuildHistoryForPlayer(playerA);
        Assert.Single(historyA.PublicMessages);
        Assert.Equal(2, historyA.DirectMessages.Count);
        Assert.DoesNotContain(historyA.DirectMessages, m => m.Text == "private from B");

        RoomChatHistoryDto historyB = buffer.BuildHistoryForPlayer(playerB);
        Assert.Single(historyB.DirectMessages);
        Assert.Equal("private from B", historyB.DirectMessages[0].Text);
    }

    [Fact]
    public void MuteAndResolve_UpdateStateCorrectly()
    {
        RoomChatBuffer buffer = new();
        Guid playerId = Guid.NewGuid();
        RoomChatMessageDto dm = buffer.AddDirectMessage(NewMessage(ChatChannel.DirectToHost, playerId, "pause please", DateTimeOffset.UtcNow));

        buffer.SetPlayerMuted(playerId, true);
        Assert.True(buffer.IsPlayerMuted(playerId));
        Assert.True(buffer.BuildHistoryForPlayer(playerId).IsCallerMuted);
        Assert.Contains(playerId, buffer.GetMutedPlayerIds());

        RoomChatMessageDto? resolved = buffer.SetDirectMessageResolved(dm.MessageId, true);
        Assert.NotNull(resolved);
        Assert.True(resolved.IsResolved);

        buffer.SetPlayerMuted(playerId, false);
        Assert.False(buffer.IsPlayerMuted(playerId));
    }

    private static RoomChatMessageDto NewMessage(ChatChannel channel, Guid senderId, string text, DateTimeOffset sentAt) =>
        new(Guid.NewGuid(), channel, senderId, "Player", false, null, null, text, sentAt);
}
