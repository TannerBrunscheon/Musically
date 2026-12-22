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
/// [Layer 2] Pure decision evaluator for host room options mutations.
/// All four `Game Rules` sub-records are Lobby-locked; AV/pacing fields remain live-editable.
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

        ScoringRulesDto nextScoring = options.Scoring is not null
            ? RoomOptionsNormalizer.NormalizeScoringRules(options.Scoring)
            : state.Options.Scoring;
        RevealRulesDto nextReveals = options.Reveals is not null
            ? RoomOptionsNormalizer.NormalizeRevealRules(options.Reveals)
            : state.Options.Reveals;
        MatchingRulesDto nextMatching = options.Matching is not null
            ? RoomOptionsNormalizer.NormalizeMatchingRules(options.Matching)
            : state.Options.Matching;
        PacingRulesDto nextPacing = options.Pacing is not null
            ? RoomOptionsNormalizer.NormalizePacingRules(options.Pacing)
            : state.Options.Pacing;
        RaffleOptionsDto currentRaffles = state.Options.Raffles ?? RaffleOptionsDto.CreateDefault(enabled: true);
        RaffleOptionsDto nextRaffles = options.Raffles is not null
            ? options.Raffles with
            {
                Rules = options.Raffles.Rules is { Count: > 0 }
                    ? options.Raffles.Rules
                    : RaffleOptionsDto.DefaultRules
            }
            : currentRaffles;

        ThemeRulesDto currentTheme = state.Options.Theme ?? ThemeRulesDto.Default;
        ThemeRulesDto nextTheme = options.Theme is not null
            ? RoomOptionsNormalizer.NormalizeThemeRules(options.Theme)
            : currentTheme;

        ChatOptionsDto currentChat = state.Options.Chat ?? ChatOptionsDto.Default;
        ChatOptionsDto nextChat = options.Chat ?? currentChat;

        bool gameRulesChanged =
            nextScoring != state.Options.Scoring ||
            nextReveals != state.Options.Reveals ||
            nextMatching != state.Options.Matching ||
            nextPacing != state.Options.Pacing ||
            nextRaffles.Enabled != currentRaffles.Enabled ||
            !(nextRaffles.Rules ?? []).SequenceEqual(currentRaffles.Rules ?? []) ||
            nextTheme != currentTheme;

        if (gameRulesChanged && !state.IsLobby)
        {
            throw new InvalidOperationException("Game rules cannot be changed once the game has started.");
        }

        int nextRevealIntervalMs = validatedRevealMs ?? state.ScoreboardRevealIntervalMs;
        bool wasAutoAdvance = state.AutoAdvanceEnabled;
        bool nextAutoAdvance = options.AutoAdvanceEnabled ?? state.AutoAdvanceEnabled;
        int nextSummaryDurationMs = options.SummaryDurationMs.HasValue
            ? RoomOptionsNormalizer.ClampSummaryDurationMs(options.SummaryDurationMs.Value)
            : state.SummaryDurationMs;
        bool resetAutoAdvancing = options.AutoAdvanceEnabled.HasValue || options.SummaryDurationMs.HasValue;
        bool resetSummaryHoldTimer = resetAutoAdvancing && nextAutoAdvance && !wasAutoAdvance && state.IsSummaryPhase;

        RoomOptionsDto nextOptions = new(
            nextScoring,
            nextReveals,
            nextMatching,
            nextPacing,
            nextAutoAdvance,
            nextSummaryDurationMs,
            nextRevealIntervalMs,
            nextRaffles,
            nextTheme,
            nextChat);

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
