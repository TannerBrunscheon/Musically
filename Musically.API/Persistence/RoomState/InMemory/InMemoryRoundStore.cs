using System.Security.Cryptography;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.Shared;
using Musically.API.Security;

using Musically.API.Persistence.RoomState;

namespace Musically.API.Persistence.RoomState.InMemory;

public sealed class InMemoryRoundStore(InMemoryRoomDatabase database) : IRoundStore
{
    public Task<SelectedTrack> SelectNextTrackAsync(
        string roomCode,
        CancellationToken cancellationToken = default) =>
        SelectNextTrackAsync(roomCode, providerType: null, allowedTrackIds: null, preferredTrackId: null, cancellationToken);

    public Task<SelectedTrack> SelectNextTrackAsync(
        string roomCode,
        string? providerType,
        IReadOnlyCollection<Guid>? allowedTrackIds,
        Guid? preferredTrackId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        database.Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room);
        return Task.FromResult(database.SelectTrackCore(room, providerType, allowedTrackIds, preferredTrackId));
    }

    public Task<StartedRoundRecord> StartRoundAsync(
        string roomCode,
        Guid hostUserId,
        string hostToken,
        int roundNumber,
        int gameRoundNumber,
        int songNumber,
        string maskedInitial,
        string? providerType = null,
        IReadOnlyCollection<Guid>? allowedTrackIds = null,
        Guid? preferredTrackId = null,
        CancellationToken cancellationToken = default) =>
        StartRoundCoreAsync(
            roomCode,
            hostUserId,
            hostToken,
            verifyHostToken: true,
            roundNumber,
            gameRoundNumber,
            songNumber,
            maskedInitial,
            providerType,
            allowedTrackIds,
            preferredTrackId,
            cancellationToken);

    public Task<StartedRoundRecord> StartRoundForAutoAdvanceAsync(
        string roomCode,
        Guid hostUserId,
        int roundNumber,
        int gameRoundNumber,
        int songNumber,
        string maskedInitial,
        string? providerType = null,
        IReadOnlyCollection<Guid>? allowedTrackIds = null,
        Guid? preferredTrackId = null,
        CancellationToken cancellationToken = default) =>
        StartRoundCoreAsync(
            roomCode,
            hostUserId,
            hostToken: null,
            verifyHostToken: false,
            roundNumber,
            gameRoundNumber,
            songNumber,
            maskedInitial,
            providerType,
            allowedTrackIds,
            preferredTrackId,
            cancellationToken);

    public Task UpdateRoundPlanConfigAsync(
        string roomCode,
        RoomRoundPlanSpec updatedPlan,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(updatedPlan);
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (database.Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room))
        {
            lock (room)
            {
                room.RoundPlans[updatedPlan.GameRoundNumber] = updatedPlan;
            }
        }

        return Task.CompletedTask;
    }

    public Task SyncRoundPlansAndTotalRoundsAsync(
        string roomCode,
        int totalRounds,
        IReadOnlyList<RoomRoundPlanSpec> plans,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plans);
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        if (database.Rooms.TryGetValue(normalizedCode, out InMemoryRoomEntry? room))
        {
            lock (room)
            {
                room.TotalRounds = totalRounds;
                room.RoundPlans.Clear();
                foreach (RoomRoundPlanSpec plan in plans)
                {
                    room.RoundPlans[plan.GameRoundNumber] = plan;
                }
            }
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SelectedTrack>> GetTracksByIdsAsync(
        IReadOnlyCollection<Guid> trackIds,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(database.GetSelectedTracksByIds(trackIds));
    }

    public Task CompleteRoundAsync(
        string roomCode,
        Guid roundId,
        DateTimeOffset endedAtUtc,
        CompleteRoundPersistenceOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        _ = roundId;
        _ = endedAtUtc;
        cancellationToken.ThrowIfCancellationRequested();
        database.SetRoomStatus(roomCode, options?.NextRoomStatus ?? RoomStatus.RoundSummary);
        return Task.CompletedTask;
    }

    private Task<StartedRoundRecord> StartRoundCoreAsync(
        string roomCode,
        Guid hostUserId,
        string? hostToken,
        bool verifyHostToken,
        int roundNumber,
        int requestedGameRoundNumber,
        int requestedSongNumber,
        string maskedInitial,
        string? providerType,
        IReadOnlyCollection<Guid>? allowedTrackIds,
        Guid? preferredTrackId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);

        InMemoryRoomEntry room = database.Rooms.GetOrAdd(normalizedCode, code => new InMemoryRoomEntry
        {
            RoomCode = code,
            HostUserId = hostUserId,
            HostTokenHash = string.IsNullOrWhiteSpace(hostToken) ? string.Empty : SecurityGuards.HashHostToken(hostToken),
            TotalRounds = 20,
            SongsPerRound = 50
        });

        lock (room)
        {
            if (room.HostUserId != hostUserId ||
                (verifyHostToken && !SecurityGuards.VerifyHostToken(hostToken, room.HostTokenHash)))
            {
                throw new InvalidOperationException("Invalid host credentials for this room.");
            }

            if (room.Status == RoomStatus.Finished)
            {
                throw new InvalidOperationException($"Room '{normalizedCode}' has already finished.");
            }

            int songsPerRound = Math.Max(1, room.SongsPerRound);
            int gameRoundNumber = requestedGameRoundNumber > 0
                ? requestedGameRoundNumber
                : (songsPerRound <= 1 ? roundNumber : ((Math.Max(1, roundNumber) - 1) / songsPerRound) + 1);
            int songNumber = requestedSongNumber > 0
                ? requestedSongNumber
                : (songsPerRound <= 1 ? 1 : ((Math.Max(1, roundNumber) - 1) % songsPerRound) + 1);

            if (gameRoundNumber < 1 || gameRoundNumber > room.TotalRounds)
            {
                throw new InvalidOperationException($"Game round number {gameRoundNumber} is outside room total rounds (1..{room.TotalRounds}).");
            }

            room.RoundPlans.TryGetValue(gameRoundNumber, out RoomRoundPlanSpec? plan);
            int effectiveSongsInRound = Math.Max(1, plan?.EffectiveSongsCount ?? songsPerRound);
            if (songNumber < 1 || songNumber > effectiveSongsInRound)
            {
                throw new InvalidOperationException($"Song number {songNumber} is outside round {gameRoundNumber} songs (1..{effectiveSongsInRound}).");
            }

            string? effectiveProvider = !string.IsNullOrWhiteSpace(providerType)
                ? providerType
                : plan?.ProviderType;
            IReadOnlyCollection<Guid>? effectiveAllowed = allowedTrackIds is { Count: > 0 }
                ? allowedTrackIds
                : plan?.PlaylistTrackIds;

            Guid? resolvedPreferredId = preferredTrackId;
            if (!resolvedPreferredId.HasValue &&
                plan?.QueuedTrackIds is { Count: > 0 } queuedIds &&
                songNumber - 1 >= 0 &&
                songNumber - 1 < queuedIds.Count)
            {
                resolvedPreferredId = queuedIds[songNumber - 1];
            }

            SelectedTrack track = database.SelectTrackCore(room, effectiveProvider, effectiveAllowed, resolvedPreferredId);
            room.UsedTrackIds.Add(track.TrackId);
            room.CurrentRoundNumber = roundNumber;
            room.CurrentGameRoundNumber = gameRoundNumber;
            room.CurrentSongNumber = songNumber;
            room.Status = RoomStatus.Buffering;
            room.HeartbeatUtc = DateTimeOffset.UtcNow;

            int revealSeed = RandomNumberGenerator.GetInt32(1, int.MaxValue);
            return Task.FromResult(new StartedRoundRecord(
                Guid.NewGuid(),
                normalizedCode,
                roundNumber,
                room.TotalRounds,
                revealSeed,
                maskedInitial ?? string.Empty,
                track,
                gameRoundNumber,
                songNumber,
                effectiveSongsInRound));
        }
    }
}
