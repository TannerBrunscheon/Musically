using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Hubs;
using Musically.API.Persistence.RoomState;
using Musically.API.Persistence.Shared;

namespace Musically.API.Game.Guessing;

/// <summary>
/// Hot-path guess evaluation. Never performs synchronous or blocking database I/O.
/// </summary>
public sealed class GuessEvaluationService(
    RoomRegistry registry,
    RoomBroadcaster broadcaster,
    ISolveEventSink solveEventSink,
    TimeProvider timeProvider)
{
    public async Task SubmitGuessAsync(
        string roomCode,
        string playerSessionId,
        Guid roundId,
        string guessText,
        IGameClient? caller = null,
        string? connectionId = null,
        CancellationToken cancellationToken = default)
    {
        RoomRuntimeState state = registry.RequireRoom(roomCode);
        string normalizedSid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        IGameClient targetCaller = caller
            ?? (connectionId is not null
                ? broadcaster.Client(connectionId)
                : throw new ArgumentException("Either caller or connectionId must be provided."));

        GuessDecisionResult result;
        await using (RoomLockHandle roomLock = await state.AcquireLockAsync(cancellationToken))
        {
            result = GuessEvaluationDecisions.EvaluateGuess(
                state,
                normalizedSid,
                roundId,
                guessText,
                timeProvider.GetUtcNow());
            roomLock.Release(); // Hot-path invariant: release per-room lock before async enqueue and SignalR dispatch.
        }

        if (result.SolveEvent is not null)
        {
            _ = solveEventSink.TryEnqueue(result.SolveEvent);
        }

        await (result.Outcome switch
        {
            GuessRejectedOutcome rejected => targetCaller.GuessRejected(
                roundId,
                rejected.Reason,
                rejected.CooldownRemainingMs),
            GuessAcceptedOutcome accepted => DispatchAcceptedGuessAsync(state.RoomCode, roundId, targetCaller, accepted)
        });
    }

    private async Task DispatchAcceptedGuessAsync(
        string roomCode,
        Guid roundId,
        IGameClient targetCaller,
        GuessAcceptedOutcome accepted)
    {
        string targetWire = accepted.Target.ToWire();
        await targetCaller.GuessAccepted(
            roundId,
            targetWire,
            accepted.PointsAwarded,
            accepted.TotalScore,
            accepted.RankInRound,
            accepted.FullySolved);
        await broadcaster.Host(roomCode)
            .PlayerSolvedNotification(
                accepted.PublicPlayerId,
                accepted.DisplayName,
                targetWire,
                accepted.PointsAwarded,
                accepted.TotalScore,
                accepted.SolveTimeMs,
                accepted.FullySolved);
    }
}
