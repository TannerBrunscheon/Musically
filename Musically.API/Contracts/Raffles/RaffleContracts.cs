namespace Musically.API.Contracts;

/// <summary>
/// Lifecycle status of a single minted drink raffle ticket.
/// </summary>
public enum RaffleTicketStatus
{
    Active = 0,
    WonPendingClaim = 1,
    Claimed = 2,
    HandedOut = 3,
    Voided = 4
}

/// <summary>
/// Lifecycle status of the room's active drink raffle draw.
/// </summary>
public enum RaffleDrawStatus
{
    Idle = 0,
    Spinning = 1,
    PendingClaim = 2,
    Claimed = 3,
    HandedOut = 4,
    Voided = 5
}

/// <summary>
/// Extensible single raffle ticket rule configuration entry carried inside <see cref="RaffleOptionsDto"/>.
/// Future rule types plug in via <c>RuleKey</c> + <c>IRaffleTicketRule</c> without schema changes.
/// </summary>
[GenerateSerializer]
public sealed record RaffleRuleConfigDto(
    [property: Id(0)] string RuleKey,
    [property: Id(1)] bool Enabled = true,
    [property: Id(2)] int TicketsAwarded = 1,
    [property: Id(3)] string? Suffix = null,
    [property: Id(4)] int Priority = 0);

/// <summary>
/// Lobby-locked drink raffle configuration persisted inside <see cref="RoomOptionsDto"/>.
/// </summary>
[GenerateSerializer]
public sealed record RaffleOptionsDto(
    [property: Id(0)] bool Enabled = true,
    [property: Id(1)] IReadOnlyList<RaffleRuleConfigDto>? Rules = null)
{
    public const string RuleSongParticipation = "song_participation";
    public const string RuleSongWinner = "song_winner";
    public const string RuleSongScoreSuffix = "song_score_suffix";
    public const string RuleSongScoreContains = "song_score_contains";

    public static IReadOnlyList<RaffleRuleConfigDto> DefaultRules =>
    [
        new(RuleSongParticipation, Enabled: true, TicketsAwarded: 1, Suffix: null, Priority: 10),
        new(RuleSongWinner, Enabled: true, TicketsAwarded: 1, Suffix: null, Priority: 20),
        new(RuleSongScoreContains, Enabled: true, TicketsAwarded: 1, Suffix: "11", Priority: 30),
        new(RuleSongScoreSuffix, Enabled: true, TicketsAwarded: 11, Suffix: "111", Priority: 40)
    ];

    public static RaffleOptionsDto CreateDefault(bool enabled = true) =>
        new(enabled, DefaultRules);

    public bool Equals(RaffleOptionsDto? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (Enabled != other.Enabled) return false;
        IReadOnlyList<RaffleRuleConfigDto> left = Rules ?? [];
        IReadOnlyList<RaffleRuleConfigDto> right = other.Rules ?? [];
        return left.SequenceEqual(right);
    }

    public override int GetHashCode()
    {
        HashCode hash = new();
        hash.Add(Enabled);
        if (Rules is not null)
        {
            foreach (RaffleRuleConfigDto rule in Rules)
            {
                hash.Add(rule);
            }
        }
        return hash.ToHashCode();
    }
}

/// <summary>
/// Public/Host-safe projection of a single numbered drink raffle ticket (`#001`, `#002`, ...).
/// Never exposes <c>playerSessionId</c>.
/// </summary>
[GenerateSerializer]
public sealed record RaffleTicketDto(
    [property: Id(0)] int TicketNumber,
    [property: Id(1)] Guid PlayerId,
    [property: Id(2)] string DisplayName,
    [property: Id(3)] string RuleKey,
    [property: Id(4)] string ReasonLabel,
    [property: Id(5)] int GameRoundNumber,
    [property: Id(6)] int SongNumber,
    [property: Id(7)] RaffleTicketStatus Status,
    [property: Id(8)] Guid? TeamId = null);

/// <summary>
/// Spoiler-safe draw state broadcast to Host, Stage, and Players.
/// Winner fields remain <c>null</c> while <see cref="Status"/> is <see cref="RaffleDrawStatus.Spinning"/>.
/// </summary>
[GenerateSerializer]
public sealed record RaffleDrawPublicDto(
    [property: Id(0)] Guid DrawId,
    [property: Id(1)] RaffleDrawStatus Status,
    [property: Id(2)] int EligibleTicketCount,
    [property: Id(3)] int EligiblePlayerCount,
    [property: Id(4)] int SpinDurationMs,
    [property: Id(5)] int SpinSeed,
    [property: Id(6)] int? WinningTicketNumber = null,
    [property: Id(7)] Guid? WinnerPlayerId = null,
    [property: Id(8)] string? WinnerDisplayName = null,
    [property: Id(9)] string? WinnerReasonLabel = null,
    [property: Id(10)] Guid? WinnerTeamId = null);

/// <summary>
/// Private per-player notification pushed on song completion when a player earns raffle ticket(s).
/// </summary>
[GenerateSerializer]
public sealed record RaffleTicketAwardNotificationDto(
    [property: Id(0)] IReadOnlyList<RaffleTicketDto> Tickets,
    [property: Id(1)] int TotalActiveTickets,
    [property: Id(2)] string SummaryMessage);

/// <summary>
/// Host Admin Console raffle ledger and draw eligibility snapshot.
/// </summary>
[GenerateSerializer]
public sealed record RaffleHostLedgerDto(
    [property: Id(0)] IReadOnlyList<RaffleTicketDto> Tickets,
    [property: Id(1)] IReadOnlyList<Guid> ExcludedPlayerIds,
    [property: Id(2)] IReadOnlyList<Guid> ExcludedTeamIds,
    [property: Id(3)] int EligibleTicketCount,
    [property: Id(4)] int EligiblePlayerCount,
    [property: Id(5)] RaffleDrawPublicDto? ActiveDraw);
