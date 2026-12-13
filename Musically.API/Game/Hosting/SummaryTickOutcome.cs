namespace Musically.API.Game.Hosting;

public sealed record DeferSummaryAction;

public sealed record FinishGameSummaryAction(Guid HostUserId);

public sealed record AdvanceRoundSummaryAction(Guid HostUserId);

/// <summary>
/// Discriminated union representing the transition decision on a SongSummary / RoundSummary auto-advance tick.
/// </summary>
public union SummaryTickOutcome(
    DeferSummaryAction,
    FinishGameSummaryAction,
    AdvanceRoundSummaryAction);
