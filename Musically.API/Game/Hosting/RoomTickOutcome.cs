using Musically.API.Contracts;
using Musically.API.Game.Flow;

namespace Musically.API.Game.Hosting;

public sealed record NoTickAction;

public sealed record PauseRoundTickAction(Guid RoundId, int ElapsedMs, int LastKnownOffsetMs);

public sealed record RevealCharactersTickAction(Guid RoundId, List<CharRevealDto> Reveals);

/// <summary>
/// Discriminated union representing the mutually exclusive transition produced by a 250ms room tick.
/// </summary>
public union RoomTickOutcome(
    NoTickAction,
    PauseRoundTickAction,
    RevealCharactersTickAction,
    EndRoundTickAction);
