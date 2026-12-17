using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Shared;

namespace Musically.API.Game.Options;

/// <summary>
/// [Layer 2] Dispatch payload produced after updating live room options inside a grain turn.
/// </summary>
[EngineLayer(EngineTier.Feature)]
public sealed record UpdatedRoomOptionsDispatch(
    string RoomCode,
    RoomOptionsDto UpdatedOptions);

/// <summary>
/// [Layer 2] Pure decision evaluator for host live room options mutations.
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure room options update decisions")]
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

        ScoringMode nextScoringMode = state.ScoringMode;
        if (options.ScoringMode.HasValue && options.ScoringMode.Value != state.ScoringMode)
        {
            if (!state.IsLobby)
            {
                throw new InvalidOperationException("Scoring mode cannot be changed once the game has started.");
            }

            nextScoringMode = options.ScoringMode.Value;
        }

        bool nextEndSongEarly = options.EndSongEarlyEnabled ?? state.EndSongEarlyEnabled;
        int nextRevealIntervalMs = validatedRevealMs ?? state.ScoreboardRevealIntervalMs;
        bool wasAutoAdvance = state.AutoAdvanceEnabled;
        bool nextAutoAdvance = options.AutoAdvanceEnabled ?? state.AutoAdvanceEnabled;
        int nextSummaryDurationMs = options.SummaryDurationMs.HasValue
            ? RoomRuntimeState.ClampSummaryDurationMs(options.SummaryDurationMs.Value)
            : state.SummaryDurationMs;
        bool resetAutoAdvancing = options.AutoAdvanceEnabled.HasValue || options.SummaryDurationMs.HasValue;
        bool resetSummaryHoldTimer = resetAutoAdvancing && nextAutoAdvance && !wasAutoAdvance && state.IsSummaryPhase;

        RoomOptionsDto nextOptions = new(
            nextScoringMode,
            nextEndSongEarly,
            nextAutoAdvance,
            nextSummaryDurationMs,
            nextRevealIntervalMs);

        state.RecordAndApplyEvent(
            new RoomOptionsUpdatedEvent(
                nextOptions,
                resetAutoAdvancing,
                resetSummaryHoldTimer),
            nowUtc);

        RoomOptionsDto updatedOptions = state.BuildRoomOptionsDto();
        return new UpdatedRoomOptionsDispatch(state.RoomCode, updatedOptions);
    }
}
