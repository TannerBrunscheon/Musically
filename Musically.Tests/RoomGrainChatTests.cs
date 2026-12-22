using Microsoft.AspNetCore.SignalR;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Chat;
using Musically.API.Game.Engine;
using Musically.API.Game.Grains;
using Musically.API.Hubs;
using Musically.API.Persistence.Shared;
using Musically.API.Security;
using Xunit;

namespace Musically.Tests;

public sealed class RoomGrainChatTests
{
    private const string RoomCode = "CHAT12";
    private const string HostToken = "host-secret-token";
    private static readonly Guid HostUserId = Guid.NewGuid();

    [Fact]
    public async Task DirectMessageAndHostReply_DeliverOnlyToHostAndSender_NeverPlayersOrDisplay()
    {
        (RoomRuntimeState state, RoomChatBuffer buffer, ConnectionBindingRegistry bindings, RecordingHubContext hub, RoomGrainChatHandler handler) = CreateHarness();
        (string sidA, Guid pidA, string connA) = AddPlayer(state, bindings, "Alice", "conn-a");
        (_, _, string connB) = AddPlayer(state, bindings, "Bob", "conn-b");

        ChatSendOutcomeDto dm = await handler.SendPlayerMessageAsync(state, sidA, "Turn up the speaker!", ChatChannel.DirectToHost, connA);
        Assert.True(dm.Accepted);

        Assert.Contains(hub.Sent, s => s.Target == RoomDomainRules.HostGroup(RoomCode) && s.Event == "DirectChatMessageReceived");
        Assert.Contains(hub.Sent, s => s.Target == connA && s.Event == "DirectChatMessageReceived");
        Assert.DoesNotContain(hub.Sent, s => s.Target == connB);
        Assert.DoesNotContain(hub.Sent, s => s.Target == RoomDomainRules.PlayersGroup(RoomCode));
        Assert.DoesNotContain(hub.Sent, s => s.Target == RoomDomainRules.DisplayGroup(RoomCode));

        hub.Sent.Clear();
        ChatSendOutcomeDto reply = await handler.SendHostMessageAsync(state, HostUserId, HostToken, "Got it, adjusting!", pidA, dm.Message!.MessageId);
        Assert.True(reply.Accepted);
        Assert.True(reply.Message!.IsHost);
        Assert.Contains(hub.Sent, s => s.Target == RoomDomainRules.HostGroup(RoomCode) && s.Event == "DirectChatMessageReceived");
        Assert.Contains(hub.Sent, s => s.Target == connA && s.Event == "DirectChatMessageReceived");
        Assert.DoesNotContain(hub.Sent, s => s.Target == connB);
        Assert.DoesNotContain(hub.Sent, s => s.Target == RoomDomainRules.PlayersGroup(RoomCode));
        Assert.DoesNotContain(hub.Sent, s => s.Target == RoomDomainRules.DisplayGroup(RoomCode));

        RoomChatMessageDto? resolved = await handler.ResolveDirectMessageAsync(state, HostUserId, HostToken, dm.Message.MessageId, true);
        Assert.NotNull(resolved);
        Assert.True(resolved.IsResolved);
        Assert.Empty(buffer.BuildHistoryForHost().PublicMessages);
    }

    [Fact]
    public async Task PublicChat_BroadcastsToHostAndPlayers_NeverDisplay_AndBlocksSpoilersUnderStrictMatching()
    {
        (RoomRuntimeState state, _, ConnectionBindingRegistry bindings, RecordingHubContext hub, RoomGrainChatHandler handler) = CreateHarness();
        state.HydrateRecoveredStatus(RoomStatus.Playing);
        state.Options = state.Options with
        {
            Matching = state.Options.Matching with { TypoTolerance = TypoTolerance.Strict, StripEditionTags = false }
        };
        CombinedRevealSchedule schedule = RevealScheduleBuilder.BuildCombined("Smells Like Teen Spirit (Remastered)", "Nirvana", 30000, new Random(42));
        state.CurrentRound = new RoomRoundConfig(
            Guid.NewGuid(), 1, Guid.NewGuid(), "local", "/audio/test.mp3", "Smells Like Teen Spirit (Remastered)",
            "Smells Like Teen Spirit (Remastered)", "Nirvana", null, 0, 30000, 42,
            schedule.InitialTitleMask, schedule.InitialArtistMask, schedule,
            GameRoundNumber: 1, SongNumber: 1);
        (string sidA, _, string connA) = AddPlayer(state, bindings, "Alice", "conn-a");

        ChatSendOutcomeDto blocked = await handler.SendPlayerMessageAsync(state, sidA, "is this nirvana?", ChatChannel.Public, connA);
        Assert.False(blocked.Accepted);
        Assert.Equal("SpoilerBlocked", blocked.Rejection?.ReasonCode);
        Assert.DoesNotContain(hub.Sent, s => s.Event == "RoomChatMessageReceived");
        Assert.Contains(hub.Sent, s => s.Target == connA && s.Event == "ChatMessageRejected");

        hub.Sent.Clear();
        ChatSendOutcomeDto allowed = await handler.SendPlayerMessageAsync(state, sidA, "great energy tonight!", ChatChannel.Public, connA);
        Assert.True(allowed.Accepted);
        Assert.Contains(hub.Sent, s => s.Target == RoomDomainRules.HostGroup(RoomCode) && s.Event == "RoomChatMessageReceived");
        Assert.Contains(hub.Sent, s => s.Target == RoomDomainRules.PlayersGroup(RoomCode) && s.Event == "RoomChatMessageReceived");
        Assert.DoesNotContain(hub.Sent, s => s.Target == RoomDomainRules.DisplayGroup(RoomCode));
    }

    [Fact]
    public async Task GlobalMuteAndPausedActivePlay_BlockPublicChat_KeepDirectToHostOpen()
    {
        (RoomRuntimeState state, _, ConnectionBindingRegistry bindings, _, RoomGrainChatHandler handler) = CreateHarness();
        state.HydrateRecoveredStatus(RoomStatus.Playing);
        state.Options = state.Options with { Chat = new ChatOptionsDto(Enabled: true, AllowPublicChatDuringActivePlay: false, GlobalMute: false) };
        (string sidA, _, string connA) = AddPlayer(state, bindings, "Alice", "conn-a");

        ChatSendOutcomeDto pausedPublic = await handler.SendPlayerMessageAsync(state, sidA, "hello?", ChatChannel.Public, connA);
        Assert.False(pausedPublic.Accepted);
        Assert.Equal("PublicChatPaused", pausedPublic.Rejection?.ReasonCode);

        ChatSendOutcomeDto dm = await handler.SendPlayerMessageAsync(state, sidA, "audio froze", ChatChannel.DirectToHost, connA);
        Assert.True(dm.Accepted);

        state.Options = state.Options with { Chat = new ChatOptionsDto(Enabled: true, AllowPublicChatDuringActivePlay: true, GlobalMute: true) };
        ChatSendOutcomeDto mutedPublic = await handler.SendPlayerMessageAsync(state, sidA, "anyone here?", ChatChannel.Public, connA);
        Assert.False(mutedPublic.Accepted);
        Assert.Equal("GlobalMute", mutedPublic.Rejection?.ReasonCode);

        state.Options = state.Options with { Chat = new ChatOptionsDto(Enabled: false, AllowPublicChatDuringActivePlay: true, GlobalMute: false) };
        ChatSendOutcomeDto disabledDm = await handler.SendPlayerMessageAsync(state, sidA, "still there?", ChatChannel.DirectToHost, connA);
        Assert.False(disabledDm.Accepted);
        Assert.Equal("ChatDisabled", disabledDm.Rejection?.ReasonCode);
    }

    [Fact]
    public async Task PerPlayerMute_BlocksBothChannelsUntilUnmuted()
    {
        (RoomRuntimeState state, _, ConnectionBindingRegistry bindings, _, RoomGrainChatHandler handler) = CreateHarness();
        (string sidA, Guid pidA, string connA) = AddPlayer(state, bindings, "Alice", "conn-a");

        await handler.SetPlayerChatMuteAsync(state, HostUserId, HostToken, pidA, isMuted: true);
        ChatSendOutcomeDto blocked = await handler.SendPlayerMessageAsync(state, sidA, "spam", ChatChannel.Public, connA);
        Assert.False(blocked.Accepted);
        Assert.Equal("PlayerMuted", blocked.Rejection?.ReasonCode);

        await handler.SetPlayerChatMuteAsync(state, HostUserId, HostToken, pidA, isMuted: false);
        ChatSendOutcomeDto allowed = await handler.SendPlayerMessageAsync(state, sidA, "sorry!", ChatChannel.Public, connA);
        Assert.True(allowed.Accepted);
    }

    private static (RoomRuntimeState, RoomChatBuffer, ConnectionBindingRegistry, RecordingHubContext, RoomGrainChatHandler) CreateHarness()
    {
        RoomRuntimeState state = new(
            RoomCode,
            HostUserId,
            "Host",
            SecurityGuards.HashHostToken(HostToken),
            totalRounds: 3);
        RoomChatBuffer buffer = new();
        ConnectionBindingRegistry bindings = new();
        RecordingHubContext hub = new();
        RoomBroadcaster broadcaster = new(hub);
        RoomGrainChatHandler handler = new(buffer, broadcaster, bindings, new GameTimeProvider());
        return (state, buffer, bindings, hub, handler);
    }

    private static (string SessionId, Guid PlayerId, string ConnectionId) AddPlayer(
        RoomRuntimeState state,
        ConnectionBindingRegistry bindings,
        string displayName,
        string connectionId)
    {
        string sid = Guid.NewGuid().ToString("N");
        Guid playerId = Guid.NewGuid();
        state.PlayersBySessionId[sid] = new RoomPlayerState
        {
            PlayerSessionId = sid,
            PublicPlayerId = playerId,
            DisplayName = displayName,
            LastSeenUtc = DateTimeOffset.UtcNow
        };
        bindings.Set(connectionId, new ConnectionBinding(state.RoomCode, ConnectionRole.Player, sid, playerId));
        return (sid, playerId, connectionId);
    }

    private sealed record RecordedSend(string Target, string Event, object? Payload);

    private sealed class RecordingHubContext : IHubContext<GameHub, IGameClient>
    {
        public List<RecordedSend> Sent { get; } = [];
        public IHubClients<IGameClient> Clients { get; }
        public IGroupManager Groups => throw new NotSupportedException();

        public RecordingHubContext()
        {
            Clients = new RecordingClients(Sent);
        }
    }

    private sealed class RecordingClients(List<RecordedSend> sent) : IHubClients<IGameClient>
    {
        public IGameClient All => throw new NotSupportedException();
        public IGameClient AllExcept(IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
        public IGameClient Client(string connectionId) => new RecordingClient(sent, [connectionId]);
        public IGameClient Clients(IReadOnlyList<string> connectionIds) => new RecordingClient(sent, connectionIds);
        public IGameClient Group(string groupName) => new RecordingClient(sent, [groupName]);
        public IGameClient GroupExcept(string groupName, IReadOnlyList<string> excludedConnectionIds) => throw new NotSupportedException();
        public IGameClient Groups(IReadOnlyList<string> groupNames) => new RecordingClient(sent, groupNames);
        public IGameClient User(string userId) => throw new NotSupportedException();
        public IGameClient Users(IReadOnlyList<string> userIds) => throw new NotSupportedException();
    }

    private sealed class RecordingClient(List<RecordedSend> sent, IReadOnlyList<string> targets) : IGameClient
    {
        private Task Record(string evt, object? payload)
        {
            foreach (string target in targets)
            {
                sent.Add(new RecordedSend(target, evt, payload));
            }
            return Task.CompletedTask;
        }

        public Task LoadTrack(Guid roundId, string providerType, string playbackUri, int startOffsetMs, int durationMs) => Task.CompletedTask;
        public Task PlayerSolvedNotification(Guid playerId, string displayName, string target, int pointsAwarded, int totalScore, int solveTimeMs, bool fullySolved) => Task.CompletedTask;
        public Task RoomRosterUpdated(int activePlayerCount, IReadOnlyList<PlayerSummaryDto> topPlayers) => Task.CompletedTask;
        public Task RoundStarted(Guid roundId, int roundNumber, int totalRounds, string initialTitleMask, string initialArtistMask, int durationMs) => Task.CompletedTask;
        public Task RevealCharacters(Guid roundId, IReadOnlyList<CharRevealDto> reveals) => Task.CompletedTask;
        public Task RoundPaused(Guid roundId, int elapsedMs) => Task.CompletedTask;
        public Task RoundResumed(Guid roundId, int elapsedMs) => Task.CompletedTask;
        public Task GameEnded(int totalRounds, IReadOnlyList<PlayerSummaryDto> finalLeaderboard) => Task.CompletedTask;
        public Task GuessAccepted(Guid roundId, string target, int pointsAwarded, int totalScore, int rankInRound, bool fullySolved) => Task.CompletedTask;
        public Task GuessRejected(Guid roundId, string reason, int cooldownMs) => Task.CompletedTask;
        public Task FullStateSync(RoomSyncSnapshotDto snapshot) => Task.CompletedTask;

        public Task RoomChatMessageReceived(RoomChatMessageDto message) => Record(nameof(RoomChatMessageReceived), message);
        public Task DirectChatMessageReceived(RoomChatMessageDto message) => Record(nameof(DirectChatMessageReceived), message);
        public Task DirectChatMessageResolved(Guid messageId, bool isResolved) => Record(nameof(DirectChatMessageResolved), (messageId, isResolved));
        public Task ChatMessageRejected(ChatMessageRejectedDto rejection) => Record(nameof(ChatMessageRejected), rejection);
        public Task RoomChatMuteUpdated(RoomChatMuteUpdatedDto mute) => Record(nameof(RoomChatMuteUpdated), mute);
    }
}
