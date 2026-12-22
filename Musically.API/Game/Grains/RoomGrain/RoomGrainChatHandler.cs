using Musically.API.Contracts;
using Musically.API.Game.Chat;
using Musically.API.Game.Engine;
using Musically.API.Game.Shared;
using Musically.API.Hubs;

namespace Musically.API.Game.Grains;

/// <summary>
/// [Layer 3] Handles ephemeral Room Chat and Direct-to-Host messaging inside a single-threaded
/// <see cref="RoomGrain"/> turn. Never writes chat messages to PostgreSQL or <c>room_events</c>.
/// </summary>
[EngineLayer(EngineTier.Host, "Ephemeral room chat & direct-to-host messaging handler")]
internal sealed class RoomGrainChatHandler(
    RoomChatBuffer chatBuffer,
    RoomBroadcaster broadcaster,
    ConnectionBindingRegistry connectionBindings,
    GameTimeProvider timeProvider)
{
    public async Task<ChatSendOutcomeDto> SendPlayerMessageAsync(
        RoomRuntimeState state,
        string normalizedPlayerSessionId,
        string rawMessageText,
        ChatChannel channel,
        string connectionId)
    {
        if (!state.PlayersBySessionId.TryGetValue(normalizedPlayerSessionId, out RoomPlayerState? player))
        {
            return Reject(channel, "PlayerNotInRoom", "You must join the room before sending chat messages.");
        }

        ChatOptionsDto chatOptions = state.Options.Chat ?? ChatOptionsDto.Default;
        if (!chatOptions.Enabled)
        {
            ChatSendOutcomeDto disabled = Reject(channel, "ChatDisabled", "Chat is currently disabled by the host.");
            await broadcaster.Client(connectionId).ChatMessageRejected(disabled.Rejection!);
            return disabled;
        }

        if (chatBuffer.IsPlayerMuted(player.PublicPlayerId))
        {
            ChatSendOutcomeDto muted = Reject(channel, "PlayerMuted", "You have been muted in chat by the host.");
            await broadcaster.Client(connectionId).ChatMessageRejected(muted.Rejection!);
            return muted;
        }

        if (channel == ChatChannel.Public)
        {
            if (chatOptions.GlobalMute)
            {
                ChatSendOutcomeDto globalMuted = Reject(channel, "GlobalMute", "Public room chat is currently muted by the host. You can still message the host directly.");
                await broadcaster.Client(connectionId).ChatMessageRejected(globalMuted.Rejection!);
                return globalMuted;
            }

            bool isActiveSongPhase = IsActiveSongPhase(state.Status);
            if (!chatOptions.AllowPublicChatDuringActivePlay && isActiveSongPhase)
            {
                ChatSendOutcomeDto paused = Reject(channel, "PublicChatPaused", "Public room chat is paused during active songs. You can still message the host directly.");
                await broadcaster.Client(connectionId).ChatMessageRejected(paused.Rejection!);
                return paused;
            }
        }

        string? text = RoomChatBuffer.NormalizeAndValidateText(rawMessageText, out ChatMessageRejectedDto? textRejection, channel);
        if (text is null)
        {
            await broadcaster.Client(connectionId).ChatMessageRejected(textRejection!);
            return new ChatSendOutcomeDto(Accepted: false, Rejection: textRejection);
        }

        DateTimeOffset nowUtc = timeProvider.GetUtcNow();
        ChatMessageRejectedDto? rateRejection = chatBuffer.CheckRateLimit(player.PublicPlayerId, channel, nowUtc);
        if (rateRejection is not null)
        {
            await broadcaster.Client(connectionId).ChatMessageRejected(rateRejection);
            return new ChatSendOutcomeDto(Accepted: false, Rejection: rateRejection);
        }

        if (channel == ChatChannel.Public)
        {
            string? spoilerKind = ChatSpoilerFilter.DetectSpoiler(
                text,
                IsActiveSongPhase(state.Status),
                state.CurrentRound?.CleanTitle,
                state.CurrentRound?.ArtistName,
                ResolveHiddenThemeAnswer(state));
            if (spoilerKind is not null)
            {
                ChatMessageRejectedDto spoilerRejection = new(
                    channel,
                    "SpoilerBlocked",
                    spoilerKind == "theme"
                        ? "Blocked: your message may spoil the secret round theme."
                        : "Blocked: your message may spoil the active song title or artist.");
                await broadcaster.Client(connectionId).ChatMessageRejected(spoilerRejection);
                return new ChatSendOutcomeDto(Accepted: false, Rejection: spoilerRejection);
            }
        }

        chatBuffer.RecordSentTimestamp(player.PublicPlayerId, channel, nowUtc);

        RoomChatMessageDto message = new(
            MessageId: Guid.NewGuid(),
            Channel: channel,
            SenderPlayerId: player.PublicPlayerId,
            SenderDisplayName: player.DisplayName,
            IsHost: false,
            RecipientPlayerId: null,
            ReplyToMessageId: null,
            Text: text,
            SentAtUtc: nowUtc,
            IsResolved: false);

        if (channel == ChatChannel.Public)
        {
            chatBuffer.AddPublicMessage(message);
            await broadcaster.HostAndPlayers(state.RoomCode).RoomChatMessageReceived(message);
        }
        else
        {
            chatBuffer.AddDirectMessage(message);
            await DeliverDirectToHostAndPlayerAsync(state.RoomCode, player.PublicPlayerId, message);
        }

        return new ChatSendOutcomeDto(Accepted: true, Message: message);
    }

    public async Task<ChatSendOutcomeDto> SendHostMessageAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        string rawMessageText,
        Guid? recipientPlayerId,
        Guid? replyToMessageId)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);

        ChatChannel channel = recipientPlayerId.HasValue ? ChatChannel.DirectToHost : ChatChannel.Public;
        string? text = RoomChatBuffer.NormalizeAndValidateText(rawMessageText, out ChatMessageRejectedDto? textRejection, channel);
        if (text is null)
        {
            return new ChatSendOutcomeDto(Accepted: false, Rejection: textRejection);
        }

        if (recipientPlayerId.HasValue && !state.PlayersBySessionId.Values.Any(p => p.PublicPlayerId == recipientPlayerId.Value))
        {
            return Reject(channel, "RecipientNotFound", "Target player was not found in this room.");
        }

        if (replyToMessageId.HasValue && chatBuffer.FindDirectMessage(replyToMessageId.Value) is null)
        {
            return Reject(channel, "MessageNotFound", "The message you tried to reply to is no longer in history.");
        }

        RoomChatMessageDto message = new(
            MessageId: Guid.NewGuid(),
            Channel: channel,
            SenderPlayerId: null,
            SenderDisplayName: string.IsNullOrWhiteSpace(state.HostName) ? "Host" : state.HostName,
            IsHost: true,
            RecipientPlayerId: recipientPlayerId,
            ReplyToMessageId: replyToMessageId,
            Text: text,
            SentAtUtc: timeProvider.GetUtcNow(),
            IsResolved: false);

        if (channel == ChatChannel.Public)
        {
            chatBuffer.AddPublicMessage(message);
            await broadcaster.HostAndPlayers(state.RoomCode).RoomChatMessageReceived(message);
        }
        else
        {
            chatBuffer.AddDirectMessage(message);
            await DeliverDirectToHostAndPlayerAsync(state.RoomCode, recipientPlayerId!.Value, message);
        }

        return new ChatSendOutcomeDto(Accepted: true, Message: message);
    }

    public async Task<RoomChatMessageDto?> ResolveDirectMessageAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid messageId,
        bool isResolved)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);

        RoomChatMessageDto? updated = chatBuffer.SetDirectMessageResolved(messageId, isResolved);
        if (updated is null)
        {
            return null;
        }

        await broadcaster.Host(state.RoomCode).DirectChatMessageResolved(messageId, isResolved);
        Guid? playerId = updated.SenderPlayerId ?? updated.RecipientPlayerId;
        if (playerId.HasValue)
        {
            foreach (string connId in connectionBindings.GetConnectionIdsForPlayer(state.RoomCode, playerId.Value))
            {
                await broadcaster.Client(connId).DirectChatMessageResolved(messageId, isResolved);
            }
        }

        return updated;
    }

    public RoomChatHistoryDto GetHistoryForHost(RoomRuntimeState state, Guid hostUserId, string hostToken)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        return chatBuffer.BuildHistoryForHost();
    }

    public RoomChatHistoryDto GetHistoryForPlayer(RoomRuntimeState state, string normalizedPlayerSessionId)
    {
        if (!state.PlayersBySessionId.TryGetValue(normalizedPlayerSessionId, out RoomPlayerState? player))
        {
            return new RoomChatHistoryDto([], [], [], IsCallerMuted: false);
        }

        return chatBuffer.BuildHistoryForPlayer(player.PublicPlayerId);
    }

    public async Task<RoomChatMuteUpdatedDto> SetPlayerChatMuteAsync(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        Guid playerId,
        bool isMuted)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);

        chatBuffer.SetPlayerMuted(playerId, isMuted);
        RoomChatMuteUpdatedDto update = new(playerId, isMuted);

        await broadcaster.Host(state.RoomCode).RoomChatMuteUpdated(update);
        foreach (string connId in connectionBindings.GetConnectionIdsForPlayer(state.RoomCode, playerId))
        {
            await broadcaster.Client(connId).RoomChatMuteUpdated(update);
        }

        return update;
    }

    private async Task DeliverDirectToHostAndPlayerAsync(
        string roomCode,
        Guid playerId,
        RoomChatMessageDto message)
    {
        await broadcaster.Host(roomCode).DirectChatMessageReceived(message);
        foreach (string connId in connectionBindings.GetConnectionIdsForPlayer(roomCode, playerId))
        {
            await broadcaster.Client(connId).DirectChatMessageReceived(message);
        }
    }

    private static bool IsActiveSongPhase(RoomStatus status) =>
        status is RoomStatus.Buffering or RoomStatus.Playing or RoomStatus.Paused;

    private static string? ResolveHiddenThemeAnswer(RoomRuntimeState state)
    {
        int roundNum = state.CurrentGameRoundNumber;
        if (roundNum <= 0)
        {
            return null;
        }

        RoomRoundPlanState? plan = state.GetRoundPlan(roundNum);
        if (plan is null || !plan.IsThemeRound)
        {
            return null;
        }

        RoundThemeStateDto? themeState = state.Theme.BuildRoundThemeStateDto(state, roundNum);
        if (themeState is null || !string.IsNullOrWhiteSpace(themeState.RevealedThemeAnswer))
        {
            return null;
        }

        return RoomThemeState.ResolveSecretAnswer(plan);
    }

    private static ChatSendOutcomeDto Reject(ChatChannel channel, string reasonCode, string message) =>
        new(Accepted: false, Rejection: new ChatMessageRejectedDto(channel, reasonCode, message));
}
