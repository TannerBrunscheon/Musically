using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Hubs;
using Musically.API.Music;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;
using Musically.API.Security;

namespace Musically.API.Game.Lifecycle;

/// <summary>
/// Manages room creation, host/player joins, token recovery, lobby rosters, guest session claims, game finish,
/// and SignalR connection bind/disconnect transitions over <see cref="RoomRegistry"/>.
/// </summary>
public sealed class RoomLifecycleService(
    RoomRegistry registry,
    RoomBroadcaster broadcaster,
    IRoomCreationStore roomCreation,
    IRoomMembershipStore roomMembership,
    IRoomRosterReader roomRoster,
    IRoomLifecycleStore roomLifecycle,
    IPlayerPresenceStore playerPresence,
    TimeProvider timeProvider,
    IMusicProviderRegistry? providerRegistry = null)
{
    public Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string connectionId,
        bool autoAdvance = false,
        int summaryDurationMs = RoomRuntimeState.DefaultSummaryDurationMs,
        string providerType = "local",
        string? externalPlaylistId = null,
        CancellationToken cancellationToken = default) =>
        CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            connectionId,
            autoAdvance,
            summaryDurationMs,
            providerType,
            externalPlaylistId,
            songsPerRound: 1,
            roundConfigs: null,
            scoringMode: ScoringMode.Absolute,
            cancellationToken);

    public async Task<CreateRoomResultDto> CreateRoomAsync(
        Guid hostUserId,
        string hostName,
        int totalRounds,
        string connectionId,
        bool autoAdvance,
        int summaryDurationMs,
        string providerType,
        string? externalPlaylistId,
        int songsPerRound,
        IReadOnlyList<RoundConfigInputDto>? roundConfigs,
        ScoringMode scoringMode = ScoringMode.Absolute,
        CancellationToken cancellationToken = default,
        bool endSongEarlyEnabled = true,
        int scoreboardRevealIntervalMs = ScoreCalculator.DefaultRevealStepIntervalMs)
    {
        int clampedRounds = GameGroupNames.ClampTotalRounds(totalRounds);
        int clampedSongsPerRound = GameGroupNames.ClampSongsPerRound(songsPerRound);
        int clampedSummaryDurationMs = RoomRuntimeState.ClampSummaryDurationMs(summaryDurationMs);
        int validatedRevealIntervalMs = ScoreCalculator.ValidateRevealStepIntervalMs(scoreboardRevealIntervalMs);

        BuiltRoomPlanResult built = await RoomCreationPlanner.BuildAsync(
            providerRegistry,
            hostUserId,
            clampedRounds,
            clampedSongsPerRound,
            clampedSummaryDurationMs,
            validatedRevealIntervalMs,
            autoAdvance,
            endSongEarlyEnabled,
            providerType,
            externalPlaylistId,
            roundConfigs,
            scoringMode,
            cancellationToken);

        CreateRoomResultDto result = await roomCreation.CreateRoomAsync(
            hostUserId,
            hostName,
            totalRounds,
            registry.OwnerInstanceId,
            built.NormalizedDefaultProvider,
            built.NormalizedDefaultPlaylistId,
            built.PrimaryPlaylistTrackIds,
            built.HierarchyOptions,
            cancellationToken);

        string sanitizedHostName = RoomInputGuards.NormalizeDisplayName(hostName, "Host");
        string hostTokenHash = SecurityGuards.HashHostToken(result.HostToken);
        string displayToken = string.IsNullOrWhiteSpace(result.DisplayToken)
            ? SecurityGuards.GenerateHostToken()
            : result.DisplayToken;
        string displayTokenHash = SecurityGuards.HashHostToken(displayToken);
        if (string.IsNullOrWhiteSpace(result.DisplayToken))
        {
            await roomLifecycle.UpdateDisplayTokenHashAsync(result.RoomCode, displayTokenHash, cancellationToken);
            result = result with { DisplayToken = displayToken };
        }

        RoomRuntimeState state = RoomCreationPlanner.CreateRuntimeState(
            result.RoomCode,
            hostUserId,
            sanitizedHostName,
            hostTokenHash,
            clampedRounds,
            clampedSongsPerRound,
            scoringMode,
            displayToken,
            displayTokenHash,
            autoAdvance,
            clampedSummaryDurationMs,
            endSongEarlyEnabled,
            validatedRevealIntervalMs,
            built);

        registry.Rooms[result.RoomCode] = state;
        await BindHostConnectionAsync(state, connectionId, cancellationToken);
        return result;
    }

    public async Task<RoomSyncSnapshotDto> JoinRoomAsHostAsync(
        string roomCode,
        string hostToken,
        Guid callerUserId,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        (RoomSyncSnapshotDto dbSnapshot, RoomMusicSourceMetadata musicSource) =
            await roomMembership.JoinRoomAsHostWithMetadataAsync(
                roomCode,
                hostToken,
                callerUserId,
                cancellationToken);

        string hostTokenHash = SecurityGuards.HashHostToken(hostToken);
        RoomRuntimeState state = registry.GetOrCreateRoomFromSnapshot(dbSnapshot, callerUserId, hostTokenHash, musicSource);

        await UnbindIfChangedAsync(connectionId, dbSnapshot.RoomCode, ConnectionRole.Host, playerSessionId: null, cancellationToken);

        await using RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken);
        RoomRegistry.ApplyMusicSourceIfMissingUnderLock(state, musicSource);
        return registry.BindJoinedHostUnderLock(
            state,
            callerUserId,
            hostTokenHash,
            connectionId,
            timeProvider.GetUtcNow(),
            dbSnapshot.TopPlayers);
    }

    public async Task<(CreateRoomResultDto Credentials, RoomSyncSnapshotDto Snapshot)> RecoverHostTokenAsync(
        string roomCode,
        Guid callerUserId,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        (CreateRoomResultDto credentials, RoomSyncSnapshotDto dbSnapshot, RoomMusicSourceMetadata musicSource) =
            await roomMembership.RecoverHostTokenWithMetadataAsync(roomCode, callerUserId, cancellationToken);

        string newHash = SecurityGuards.HashHostToken(credentials.HostToken);
        RoomRuntimeState state = registry.GetOrCreateRoomFromSnapshot(dbSnapshot, callerUserId, newHash, musicSource);

        await UnbindIfChangedAsync(connectionId, credentials.RoomCode, ConnectionRole.Host, playerSessionId: null, cancellationToken);

        await using RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken);
        RoomRegistry.ApplyMusicSourceIfMissingUnderLock(state, musicSource);
        RoomSyncSnapshotDto snapshot = registry.BindJoinedHostUnderLock(
            state,
            callerUserId,
            newHash,
            connectionId,
            timeProvider.GetUtcNow(),
            dbSnapshot.TopPlayers);
        return (credentials, snapshot);
    }

    public async Task<PlayerJoinResult> JoinRoomAsPlayerAsync(
        string roomCode,
        string playerSessionId,
        Guid? userId,
        string displayName,
        string connectionId,
        CancellationToken cancellationToken = default)
    {
        string preNormalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string preNormalizedSid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        if (registry.Rooms.TryGetValue(preNormalizedCode, out RoomRuntimeState? existingRoom))
        {
            await using RoomLockHandle preLock = await existingRoom.AcquireLockAsync(cancellationToken);
            if (existingRoom.IsPlayerKicked(preNormalizedSid, userId))
            {
                throw new InvalidOperationException("Removed from room");
            }
        }

        PlayerJoinResult directoryResult = await roomMembership.JoinRoomAsPlayerAsync(
            roomCode,
            playerSessionId,
            userId,
            displayName,
            cancellationToken);

        string normalizedCode = directoryResult.Snapshot.RoomCode;
        string normalizedSid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        string sanitizedName = RoomInputGuards.NormalizeDisplayName(displayName, "Player");

        RoomRuntimeState state = registry.GetOrCreateRoomFromSnapshot(
            directoryResult.Snapshot,
            hostUserId: Guid.Empty,
            hostTokenHash: string.Empty,
            directoryResult.MusicSource);

        await UnbindIfChangedAsync(connectionId, normalizedCode, ConnectionRole.Player, normalizedSid, cancellationToken);

        await using RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken);
        RoomRegistry.ApplyMusicSourceIfMissingUnderLock(state, directoryResult.MusicSource);

        bool duplicateInMemory = state.PlayersBySessionId.Values.Any(p =>
            !string.Equals(p.PlayerSessionId, normalizedSid, StringComparison.Ordinal) &&
            string.Equals(p.DisplayName, sanitizedName, StringComparison.OrdinalIgnoreCase));
        if (duplicateInMemory)
        {
            throw new InvalidOperationException($"Username '{sanitizedName}' is already taken in this room.");
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        if (!state.PlayersBySessionId.TryGetValue(normalizedSid, out RoomPlayerState? player))
        {
            player = new RoomPlayerState
            {
                PlayerSessionId = normalizedSid,
                PublicPlayerId = directoryResult.CallerPublicPlayerId,
                UserId = userId,
                DisplayName = sanitizedName,
                TotalScore = directoryResult.Snapshot.CallerTotalScore,
                IsConnected = true,
                LastSeenUtc = now
            };
            state.PlayersBySessionId[normalizedSid] = player;
        }
        else
        {
            player.DisplayName = sanitizedName;
            player.UserId ??= userId;
            player.TotalScore = Math.Max(player.TotalScore, directoryResult.Snapshot.CallerTotalScore);
            player.IsConnected = true;
            player.LastSeenUtc = now;
        }

        player.ConnectionIds.Add(connectionId);
        registry.Connections[connectionId] = new ConnectionBinding(normalizedCode, ConnectionRole.Player, normalizedSid);

        RoomSyncSnapshotDto liveSnapshot = state.BuildSyncSnapshot(
            callerPlayerSessionId: normalizedSid,
            includeHostPlayback: false,
            nowUtc: now);

        int activeCount = Math.Max(state.ActiveConnectedPlayerCount, directoryResult.ActivePlayerCount);
        return new PlayerJoinResult(
            liveSnapshot,
            activeCount,
            liveSnapshot.TopPlayers,
            player.PublicPlayerId);
    }

    public async Task<RoomPlayersPageDto> GetRoomPlayersPageAsync(
        string roomCode,
        Guid callerUserId,
        int page = 1,
        int pageSize = 10,
        CancellationToken cancellationToken = default)
    {
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (registry.Rooms.TryGetValue(normalizedCode, out RoomRuntimeState? state))
        {
            await using RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken);
            if (state.HostUserId != Guid.Empty)
            {
                if (state.HostUserId != callerUserId)
                {
                    throw new InvalidOperationException("Room not found or caller is not the room host.");
                }

                return state.BuildConnectedPlayersPage(page, pageSize);
            }
        }

        return await roomRoster.GetRoomPlayersPageAsync(normalizedCode, callerUserId, page, pageSize, cancellationToken);
    }

    public async Task LinkClaimedPlayerSessionAsync(
        string normalizedPlayerSessionId,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        string normalizedSid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(normalizedPlayerSessionId);

        foreach (RoomRuntimeState state in registry.Rooms.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();

            LinkClaimedPlayerOutcome outcome;
            await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
            {
                outcome = LifecycleDecisions.DecideLinkClaimedPlayer(state, normalizedSid, userId);
                roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting SignalR broadcast.
            }

            if (outcome is ClaimedPlayerUpdated updated)
            {
                await broadcaster.HostAndDisplay(updated.RoomCode)
                    .RoomRosterUpdated(updated.ActivePlayerCount, updated.TopPlayers);
            }
        }
    }

    public Task FinishGameAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        CancellationToken cancellationToken = default) =>
        FinishGameCoreAsync(roomCode, hostUserId, hostToken, allowAutoAdvance: false, cancellationToken);

    internal async Task FinishGameCoreAsync(
        string roomCode,
        Guid hostUserId,
        string? hostToken,
        bool allowAutoAdvance,
        CancellationToken cancellationToken)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        FinishGameDispatch dispatch;

        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            dispatch = LifecycleDecisions.DecideFinishGame(state, hostUserId, hostToken, allowAutoAdvance);
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting DB persistence and SignalR broadcasts.
        }

        await roomLifecycle.FinishRoomAsync(dispatch.RoomCode, cancellationToken);

        IGameClient clients = broadcaster.Room(dispatch.RoomCode);
        await clients.StageSummaryUpdated(dispatch.SummaryDetails);
        await clients.GameEnded(dispatch.TotalRounds, dispatch.FinalLeaderboard);
    }

    public async Task HandleDisconnectAsync(string connectionId, CancellationToken cancellationToken = default)
    {
        if (!registry.Connections.TryRemove(connectionId, out ConnectionBinding? binding) ||
            !registry.Rooms.TryGetValue(binding.RoomCode, out RoomRuntimeState? state))
        {
            return;
        }

        DisconnectOutcome outcome;
        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            outcome = LifecycleDecisions.DecideDisconnect(state, binding, connectionId, timeProvider.GetUtcNow());
            roomLock.Release(); // Hot-path invariant: release per-room lock before awaiting DB persistence and SignalR broadcasts.
        }

        if (outcome is DisconnectedPlayerPresence player)
        {
            await playerPresence.UpdatePlayerConnectionAsync(
                player.RoomCode,
                player.PlayerSessionId,
                isConnected: false,
                cancellationToken);

            await broadcaster.HostAndDisplay(player.RoomCode)
                .RoomRosterUpdated(player.ActivePlayerCount, player.TopPlayers);
        }
    }

    internal async Task UnbindIfChangedAsync(
        string connectionId,
        string targetRoomCode,
        ConnectionRole role,
        string? playerSessionId,
        CancellationToken cancellationToken)
    {
        if (registry.IsSameBinding(connectionId, targetRoomCode, role, playerSessionId))
        {
            return;
        }

        await HandleDisconnectAsync(connectionId, cancellationToken);
    }

    private async Task BindHostConnectionAsync(
        RoomRuntimeState state,
        string connectionId,
        CancellationToken cancellationToken)
    {
        await UnbindIfChangedAsync(connectionId, state.RoomCode, ConnectionRole.Host, playerSessionId: null, cancellationToken);

        await using RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken);
        state.HostConnectionIds.Add(connectionId);
        state.HostDisconnectedAtUtc = null;
        registry.Connections[connectionId] = new ConnectionBinding(state.RoomCode, ConnectionRole.Host, PlayerSessionId: null);
    }
}
