using Musically.API.Contracts;
using Musically.API.Game.Grains;
using Musically.API.Persistence.Shared;

namespace Musically.API.Gateways;

/// <summary>
/// Edge hot-path guess submission gateway routing player guesses onto <see cref="IRoomGrain"/>.
/// </summary>
public sealed class GuessEvaluationService(IGrainFactory grains)
{
    public Task SubmitGuessAsync(
        string roomCode,
        string playerSessionId,
        Guid roundId,
        string guessText,
        IGameClient? caller = null,
        string? connectionId = null,
        CancellationToken cancellationToken = default)
    {
        _ = caller;
        _ = cancellationToken;

        string normalizedCode = RoomInputGuards.ValidateRoomCodeOrThrow(roomCode);
        string normalizedSid = RoomInputGuards.ValidatePlayerSessionIdOrThrow(playerSessionId);
        string targetConnectionId = connectionId
            ?? throw new ArgumentException("connectionId must be provided.", nameof(connectionId));

        return grains.GetGrain<IRoomGrain>(normalizedCode)
            .SubmitGuessAsync(normalizedSid, roundId, guessText, targetConnectionId);
    }
}
