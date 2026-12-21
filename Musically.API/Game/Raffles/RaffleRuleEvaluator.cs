using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game;

/// <summary>
/// [Layer 0] Input context for a single player evaluated by <see cref="IRaffleTicketRule"/> on song completion.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Pure raffle evaluation player snapshot")]
public sealed record RafflePlayerSongContext(
    string PlayerSessionId,
    Guid PublicPlayerId,
    string DisplayName,
    int SongScore,
    bool SubmittedRealGuess,
    bool IsTopSongScorer,
    Guid? TeamId = null);

/// <summary>
/// [Layer 0] Result emitted by an <see cref="IRaffleTicketRule"/> before sequential ticket numbers are assigned.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Pure raffle ticket award candidate")]
public sealed record RaffleTicketAwardCandidate(
    string PlayerSessionId,
    Guid PublicPlayerId,
    string DisplayName,
    string RuleKey,
    string ReasonLabel,
    int TicketCount,
    Guid? TeamId = null);

/// <summary>
/// [Layer 0] Pure strategy contract for extensible drink raffle ticket triggers.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Composable drink raffle ticket rule interface")]
public interface IRaffleTicketRule
{
    string RuleKey { get; }

    IReadOnlyList<RaffleTicketAwardCandidate> Evaluate(
        int gameRoundNumber,
        int songNumber,
        IReadOnlyList<RafflePlayerSongContext> players,
        IReadOnlyList<RaffleRuleConfigDto> matchingConfigs);
}

/// <summary>
/// [Layer 0] Awards ticket(s) once per song to any player who submitted at least one real guess.
/// Passing without guessing awards 0 tickets.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Raffle rule: song participation")]
public sealed class SongParticipationRule : IRaffleTicketRule
{
    public string RuleKey => RaffleOptionsDto.RuleSongParticipation;

    public IReadOnlyList<RaffleTicketAwardCandidate> Evaluate(
        int gameRoundNumber,
        int songNumber,
        IReadOnlyList<RafflePlayerSongContext> players,
        IReadOnlyList<RaffleRuleConfigDto> matchingConfigs)
    {
        RaffleRuleConfigDto? config = matchingConfigs.FirstOrDefault(c => c.Enabled && c.TicketsAwarded > 0);
        if (config is null)
        {
            return [];
        }

        List<RaffleTicketAwardCandidate> awards = [];
        foreach (RafflePlayerSongContext player in players)
        {
            if (!player.SubmittedRealGuess)
            {
                continue;
            }

            awards.Add(new RaffleTicketAwardCandidate(
                player.PlayerSessionId,
                player.PublicPlayerId,
                player.DisplayName,
                RuleKey,
                $"R{gameRoundNumber} S{songNumber} Played",
                Math.Clamp(config.TicketsAwarded, 1, 50),
                player.TeamId));
        }

        return awards;
    }
}

/// <summary>
/// [Layer 0] Awards ticket(s) to the highest-scoring player(s) on the song (ties included).
/// When <c>TeamId</c> is present (#56 Teams Mode), awards once per winning team instead of N times.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Raffle rule: song winner")]
public sealed class SongWinnerRule : IRaffleTicketRule
{
    public string RuleKey => RaffleOptionsDto.RuleSongWinner;

    public IReadOnlyList<RaffleTicketAwardCandidate> Evaluate(
        int gameRoundNumber,
        int songNumber,
        IReadOnlyList<RafflePlayerSongContext> players,
        IReadOnlyList<RaffleRuleConfigDto> matchingConfigs)
    {
        RaffleRuleConfigDto? config = matchingConfigs.FirstOrDefault(c => c.Enabled && c.TicketsAwarded > 0);
        if (config is null)
        {
            return [];
        }

        HashSet<Guid> awardedTeams = [];
        List<RaffleTicketAwardCandidate> awards = [];
        foreach (RafflePlayerSongContext player in players)
        {
            if (!player.IsTopSongScorer || player.SongScore <= 0)
            {
                continue;
            }

            if (player.TeamId.HasValue && !awardedTeams.Add(player.TeamId.Value))
            {
                continue;
            }

            awards.Add(new RaffleTicketAwardCandidate(
                player.PlayerSessionId,
                player.PublicPlayerId,
                player.DisplayName,
                RuleKey,
                $"R{gameRoundNumber} S{songNumber} Winner",
                Math.Clamp(config.TicketsAwarded, 1, 50),
                player.TeamId));
        }

        return awards;
    }
}

/// <summary>
/// [Layer 0] Awards ticket(s) when a player's song score ends in a configured digit suffix (e.g., *11 -> 1, *111 -> 11).
/// Applies longest-suffix precedence so *111 awards 11 total rather than 1 + 11.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Raffle rule: song score suffix")]
public sealed class SongScoreSuffixRule : IRaffleTicketRule
{
    public string RuleKey => RaffleOptionsDto.RuleSongScoreSuffix;

    public IReadOnlyList<RaffleTicketAwardCandidate> Evaluate(
        int gameRoundNumber,
        int songNumber,
        IReadOnlyList<RafflePlayerSongContext> players,
        IReadOnlyList<RaffleRuleConfigDto> matchingConfigs)
    {
        RaffleRuleConfigDto[] ordered = matchingConfigs
            .Where(c => c.Enabled && c.TicketsAwarded > 0 && !string.IsNullOrWhiteSpace(c.Suffix))
            .OrderByDescending(c => c.Suffix!.Trim().Length)
            .ThenByDescending(c => c.Priority)
            .ThenByDescending(c => c.TicketsAwarded)
            .ToArray();

        if (ordered.Length == 0)
        {
            return [];
        }

        List<RaffleTicketAwardCandidate> awards = [];
        foreach (RafflePlayerSongContext player in players)
        {
            if (player.SongScore <= 0)
            {
                continue;
            }

            string scoreText = player.SongScore.ToString();
            foreach (RaffleRuleConfigDto rule in ordered)
            {
                string suffix = rule.Suffix!.Trim();
                if (!scoreText.EndsWith(suffix, StringComparison.Ordinal))
                {
                    continue;
                }

                awards.Add(new RaffleTicketAwardCandidate(
                    player.PlayerSessionId,
                    player.PublicPlayerId,
                    player.DisplayName,
                    RuleKey,
                    $"R{gameRoundNumber} S{songNumber} Score *{suffix}",
                    Math.Clamp(rule.TicketsAwarded, 1, 50),
                    player.TeamId));
                break;
            }
        }

        return awards;
    }
}

/// <summary>
/// [Layer 0] Awards ticket(s) when a player's song score contains a configured digit pattern (e.g., *11* matches 1120, 411, 11).
/// Applies longest-match precedence so 111 awards 11 total rather than 1 + 11.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Raffle rule: song score contains")]
public sealed class SongScoreContainsRule : IRaffleTicketRule
{
    public string RuleKey => RaffleOptionsDto.RuleSongScoreContains;

    public IReadOnlyList<RaffleTicketAwardCandidate> Evaluate(
        int gameRoundNumber,
        int songNumber,
        IReadOnlyList<RafflePlayerSongContext> players,
        IReadOnlyList<RaffleRuleConfigDto> matchingConfigs)
    {
        RaffleRuleConfigDto[] ordered = matchingConfigs
            .Where(c => c.Enabled && c.TicketsAwarded > 0 && !string.IsNullOrWhiteSpace(c.Suffix))
            .OrderByDescending(c => c.Suffix!.Trim().Length)
            .ThenByDescending(c => c.Priority)
            .ThenByDescending(c => c.TicketsAwarded)
            .ToArray();

        if (ordered.Length == 0)
        {
            return [];
        }

        List<RaffleTicketAwardCandidate> awards = [];
        foreach (RafflePlayerSongContext player in players)
        {
            if (player.SongScore <= 0)
            {
                continue;
            }

            string scoreText = player.SongScore.ToString();
            foreach (RaffleRuleConfigDto rule in ordered)
            {
                string pattern = rule.Suffix!.Trim();
                if (!scoreText.Contains(pattern, StringComparison.Ordinal))
                {
                    continue;
                }

                awards.Add(new RaffleTicketAwardCandidate(
                    player.PlayerSessionId,
                    player.PublicPlayerId,
                    player.DisplayName,
                    RuleKey,
                    $"R{gameRoundNumber} S{songNumber} Score contains {pattern}",
                    Math.Clamp(rule.TicketsAwarded, 1, 50),
                    player.TeamId));
                break;
            }
        }

        return awards;
    }
}

/// <summary>
/// [Layer 0] Metadata descriptor enabling registry-driven raffle rule discovery and evaluation.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Descriptor for extensible drink raffle rules")]
public sealed record RaffleRuleDescriptor(
    string RuleKey,
    string Label,
    string Description,
    bool HasDigitPattern,
    bool AllowMultiple,
    int DefaultTicketsAwarded = 1,
    string? DefaultPattern = null);

/// <summary>
/// [Layer 0] Pure coordinator and descriptor registry for all registered <see cref="IRaffleTicketRule"/> evaluators.
/// Adding a new rule requires implementing <see cref="IRaffleTicketRule"/> and registering one entry here.
/// </summary>
[EngineLayer(EngineTier.Kernel, "Pure raffle rule coordinator and registry")]
public static class RaffleRuleEvaluator
{
    public static readonly IReadOnlyList<RaffleRuleDescriptor> Descriptors =
    [
        new(
            RaffleOptionsDto.RuleSongParticipation,
            "Song Participation",
            "Awards tickets once per song when a player submits at least one real guess. Passing without guessing awards 0.",
            HasDigitPattern: false,
            AllowMultiple: false,
            DefaultTicketsAwarded: 1),
        new(
            RaffleOptionsDto.RuleSongWinner,
            "Song Winner",
            "Awards tickets to the highest-scoring player(s) on the song (ties included; once per winning team in Teams Mode).",
            HasDigitPattern: false,
            AllowMultiple: false,
            DefaultTicketsAwarded: 1),
        new(
            RaffleOptionsDto.RuleSongScoreSuffix,
            "Score Ends In",
            "Awards tickets when a player’s song score ends in these digits. Longest matching suffix wins precedence (e.g., 111 replaces 11).",
            HasDigitPattern: true,
            AllowMultiple: true,
            DefaultTicketsAwarded: 2,
            DefaultPattern: "77"),
        new(
            RaffleOptionsDto.RuleSongScoreContains,
            "Score Includes",
            "Awards tickets when these digits appear anywhere in the player’s song score (e.g., 11 matches 1120 or 411). Longest match wins precedence.",
            HasDigitPattern: true,
            AllowMultiple: true,
            DefaultTicketsAwarded: 1,
            DefaultPattern: "11")
    ];

    public static readonly IReadOnlyList<IRaffleTicketRule> DefaultRules =
    [
        new SongParticipationRule(),
        new SongWinnerRule(),
        new SongScoreSuffixRule(),
        new SongScoreContainsRule()
    ];

    public static IReadOnlyList<RaffleTicketAwardCandidate> EvaluateSong(
        RaffleOptionsDto? options,
        int gameRoundNumber,
        int songNumber,
        IReadOnlyList<RafflePlayerSongContext> players,
        IReadOnlyList<IRaffleTicketRule>? evaluators = null)
    {
        if (options is null || !options.Enabled || players.Count == 0)
        {
            return [];
        }

        IReadOnlyList<RaffleRuleConfigDto> configs = options.Rules is { Count: > 0 }
            ? options.Rules
            : RaffleOptionsDto.DefaultRules;

        IReadOnlyList<IRaffleTicketRule> activeEvaluators = evaluators ?? DefaultRules;
        List<RaffleTicketAwardCandidate> allAwards = [];

        foreach (IRaffleTicketRule evaluator in activeEvaluators)
        {
            RaffleRuleConfigDto[] matching = configs
                .Where(c => string.Equals(c.RuleKey, evaluator.RuleKey, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (matching.Length == 0)
            {
                continue;
            }

            allAwards.AddRange(evaluator.Evaluate(gameRoundNumber, songNumber, players, matching));
        }

        return allAwards;
    }
}
