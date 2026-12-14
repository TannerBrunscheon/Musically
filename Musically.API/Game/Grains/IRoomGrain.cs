using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Persistence.Rooms;

namespace Musically.API.Game.Grains;

/// <summary>
/// Single-threaded Orleans virtual actor representing one trivia room keyed by uppercase <c>roomCode</c>.
/// Executes room state transitions in FIFO grain turns without manual per-room mutexes.
/// </summary>
public interface IRoomGrain : IGrainWithStringKey
{
    Task InitializeCreatedRoomAsync(InitializeCreatedRoomRequest request);

    Task<RoomSyncSnapshotDto> BindJoinedHostAsync(
        RoomSyncSnapshotDto dbSnapshot,
        Guid callerUserId,
        string hostTokenHash,
        string connectionId,
        RoomMusicSourceMetadata musicSource,
        bool isRecovery);

    Task<bool> IsPlayerKickedAsync(string normalizedPlayerSessionId, Guid? userId);

    Task<PlayerJoinResult> BindJoinedPlayerAsync(
        PlayerJoinResult directoryResult,
        string normalizedPlayerSessionId,
        Guid? userId,
        string sanitizedName,
        string connectionId);

    Task<RoomPlayersPageDto?> GetRoomPlayersPageAsync(Guid callerUserId, int page, int pageSize);

    Task LinkClaimedPlayerSessionAsync(string normalizedPlayerSessionId, Guid userId);

    Task FinishGameAsync(Guid hostUserId, string? hostToken, bool allowAutoAdvance);

    Task HandleDisconnectAsync(ConnectionBinding binding, string connectionId);
}
