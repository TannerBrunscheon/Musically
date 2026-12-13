using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Persistence.RoomState;

namespace Musically.API.Game.Options;

public sealed record UpdatedRoomOptionsDispatch(
    string RoomCode,
    RoomOptionsDto UpdatedOptions,
    RoomOptionsPersistenceRequest PersistenceRequest);

internal static class RoomOptionsDecisions
{
    public static UpdatedRoomOptionsDispatch DecideUpdateRoomOptions(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        UpdateRoomOptionsInputDto options,
        int? validatedRevealMs,
        DateTimeOffset nowUtc)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);

        if (options.ScoringMode.HasValue && options.ScoringMode.Value != state.ScoringMode)
        {
            if (state.Status != RoomStatus.Lobby)
            {
                throw new InvalidOperationException("Scoring mode cannot be changed once the game has started.");
            }

            state.ScoringMode = options.ScoringMode.Value;
        }

        if (options.EndSongEarlyEnabled.HasValue)
        {
            state.EndSongEarlyEnabled = options.EndSongEarlyEnabled.Value;
        }

        if (validatedRevealMs.HasValue)
        {
            state.ScoreboardRevealIntervalMs = validatedRevealMs.Value;
        }

        bool wasAutoAdvance = state.AutoAdvanceEnabled;
        if (options.AutoAdvanceEnabled.HasValue)
        {
            state.AutoAdvanceEnabled = options.AutoAdvanceEnabled.Value;
        }

        if (options.SummaryDurationMs.HasValue)
        {
            state.SummaryDurationMs = RoomRuntimeState.ClampSummaryDurationMs(options.SummaryDurationMs.Value);
        }

        if (options.AutoAdvanceEnabled.HasValue || options.SummaryDurationMs.HasValue)
        {
            state.IsAutoAdvancing = false;
            if (state.AutoAdvanceEnabled &&
                !wasAutoAdvance &&
                state.Status is RoomStatus.SongSummary or RoomStatus.RoundSummary)
            {
                state.RoundSummaryEnteredAtUtc = nowUtc;
                if (state.ScoreboardRevealCompleted)
                {
                    state.ScoreboardRevealCompletedAtUtc = nowUtc;
                }
            }
        }

        RoomOptionsDto updatedOptions = state.BuildRoomOptionsDto();
        RoomOptionsPersistenceRequest persistenceReq = new(
            state.RoomCode,
            updatedOptions.ScoringMode,
            updatedOptions.EndSongEarlyEnabled,
            updatedOptions.AutoAdvanceEnabled,
            updatedOptions.SummaryDurationMs,
            updatedOptions.ScoreboardRevealIntervalMs);

        return new UpdatedRoomOptionsDispatch(state.RoomCode, updatedOptions, persistenceReq);
    }
}
