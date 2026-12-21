using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Events;

[EngineLayer(EngineTier.Kernel)]
public sealed record MintedRaffleTicketRecord(
    int TicketNumber,
    string PlayerSessionId,
    Guid PublicPlayerId,
    string DisplayName,
    string RuleKey,
    string ReasonLabel,
    int GameRoundNumber,
    int SongNumber,
    Guid? TeamId = null);

[EngineLayer(EngineTier.Kernel)]
public sealed record RaffleTicketsMintedEvent(
    Guid RoundId,
    int GameRoundNumber,
    int SongNumber,
    IReadOnlyList<MintedRaffleTicketRecord> Tickets);

[EngineLayer(EngineTier.Kernel)]
public sealed record RaffleDrawStartedEvent(
    Guid DrawId,
    int WinningTicketNumber,
    int EligibleTicketCount,
    int EligiblePlayerCount,
    int SpinDurationMs,
    int SpinSeed);

[EngineLayer(EngineTier.Kernel)]
public sealed record RaffleDrawWinnerRevealedEvent(
    Guid DrawId,
    int WinningTicketNumber);

[EngineLayer(EngineTier.Kernel)]
public sealed record RaffleTicketClaimedEvent(
    Guid DrawId,
    int TicketNumber,
    Guid PublicPlayerId);

[EngineLayer(EngineTier.Kernel)]
public sealed record RaffleDrawResolvedEvent(
    Guid DrawId,
    int TicketNumber,
    Guid PublicPlayerId,
    Guid? TeamId = null);

[EngineLayer(EngineTier.Kernel)]
public sealed record RaffleDrawVoidedEvent(
    Guid DrawId,
    int TicketNumber);
