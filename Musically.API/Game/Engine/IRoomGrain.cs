using Musically.API.Contracts;
using Musically.API.Persistence.Rooms;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Engine;

/// <summary>
/// [Layer 0] Grain RPC contract for a single trivia room keyed by uppercase <c>roomCode</c>.
/// Layer 1–3 coordinators depend downward on this interface; the Layer 4 <c>RoomGrain</c> actor implements it.
/// </summary>
[EngineLayer(EngineTier.Kernel)]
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

    Task<StartRoundPreparation> PrepareStartNextRoundAsync(Guid hostUserId, string? hostToken, bool allowAutoAdvance);

    Task CancelStartingRoundAsync();

    Task CommitStartedRoundAsync(
        Guid hostUserId,
        string? hostToken,
        StartedRoundRecord started,
        SelectedTrack resolvedTrack,
        StartRoundPreparation prep);

    Task CompleteScoreboardRevealAsync(Guid hostUserId, string hostToken);

    Task NotifyStageRevealCompletedAsync(string displayToken);

    Task<RoomScoreboardsDto> GetRoomScoreboardsAsync();

    Task ResetAutoAdvanceAfterFailureAsync();

    Task ConfirmPlaybackStartedAsync(Guid hostUserId, string hostToken, Guid roundId);

    Task PausePlaybackAsync(Guid hostUserId, string hostToken, Guid roundId);

    Task SkipCurrentSongAsync(Guid hostUserId, string hostToken, Guid roundId);

    Task SyncPlaybackTimeAsync(Guid hostUserId, string hostToken, Guid roundId, int audioCurrentTimeMs);

    Task ResumePlaybackAsync(Guid hostUserId, string hostToken, Guid roundId, int audioCurrentTimeMs);

    Task SubmitGuessAsync(string normalizedPlayerSessionId, Guid roundId, string guessText, string connectionId);

    Task<GrainTickStepResult> RunTickStepAsync();
}
