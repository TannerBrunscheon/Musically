using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Leagues;

/// <summary>
/// [Layer 2] Pure normalization and validation for League default and per-Season rules (#122).
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure Season Rules normalizer & naming helper")]
public static class SeasonRulesNormalizer
{
    public const int MaxSeasonNameLength = 64;
    public const int MaxPlacementEntries = 20;
    public const int MinPlacementPoints = 0;
    public const int MaxPlacementPoints = 1000;
    public const int MinDropLowestWeeks = 0;
    public const int MaxDropLowestWeeks = 20;
    public const int MinTargetWeeks = 1;
    public const int MaxTargetWeeks = 104;

    public static SeasonRulesDto Normalize(SeasonRulesDto? rules)
    {
        SeasonRulesDto source = rules ?? SeasonRulesDto.Default;

        SeasonScoringMode scoringMode = Enum.IsDefined(source.ScoringMode)
            ? source.ScoringMode
            : SeasonScoringMode.Cumulative;

        SeasonRosterCarryOver carryOver = Enum.IsDefined(source.DefaultRosterCarryOver)
            ? source.DefaultRosterCarryOver
            : SeasonRosterCarryOver.CarryOver;

        int[] placements = (source.PlacementPoints is { Count: > 0 }
                ? source.PlacementPoints
                : SeasonRulesDto.DefaultPlacementPoints)
            .Take(MaxPlacementEntries)
            .Select(p => Math.Clamp(p, MinPlacementPoints, MaxPlacementPoints))
            .ToArray();

        if (placements.Length == 0)
        {
            placements = SeasonRulesDto.DefaultPlacementPoints.ToArray();
        }

        List<SeasonTiebreaker> tiebreakers = [];
        if (source.Tiebreakers is { Count: > 0 })
        {
            foreach (SeasonTiebreaker tb in source.Tiebreakers)
            {
                if (Enum.IsDefined(tb) && !tiebreakers.Contains(tb))
                {
                    tiebreakers.Add(tb);
                }
            }
        }

        if (tiebreakers.Count == 0)
        {
            tiebreakers.AddRange(SeasonRulesDto.DefaultTiebreakers);
        }

        return new SeasonRulesDto(
            ScoringMode: scoringMode,
            PlacementPoints: placements,
            BeyondTablePoints: Math.Clamp(source.BeyondTablePoints, MinPlacementPoints, MaxPlacementPoints),
            DropLowestWeeks: Math.Clamp(source.DropLowestWeeks, MinDropLowestWeeks, MaxDropLowestWeeks),
            Tiebreakers: tiebreakers,
            DefaultRosterCarryOver: carryOver);
    }

    public static string NormalizeName(string? name, int seasonNumber)
    {
        string trimmed = (name ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return $"Season {Math.Max(1, seasonNumber)}";
        }

        return trimmed.Length > MaxSeasonNameLength
            ? trimmed[..MaxSeasonNameLength].Trim()
            : trimmed;
    }

    public static int? NormalizeTargetWeeks(int? targetWeeks) =>
        targetWeeks.HasValue
            ? Math.Clamp(targetWeeks.Value, MinTargetWeeks, MaxTargetWeeks)
            : null;
}
