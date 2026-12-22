using System.Text.RegularExpressions;
using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Leagues;

/// <summary>
/// [Layer 2] Pure normalization and slug validation helpers for Weekly League settings (#67).
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure Weekly League settings normalizer & slug helper")]
public static partial class LeagueSettingsNormalizer
{
    public const int MinTeamSize = 2;
    public const int MaxAllowedTeamSize = 12;
    public const int MinRegularPercent = 1;
    public const int MaxRegularPercent = 100;
    public const int MinRegularWindowSize = 1;
    public const int MaxRegularWindowSize = 50;
    public const int MaxRegularLabelLength = 24;
    public const int MaxLeagueNameLength = 80;
    public const int MaxSlugLength = 64;

    public static LeagueSettingsDto Normalize(LeagueSettingsDto? settings)
    {
        LeagueSettingsDto source = settings ?? LeagueSettingsDto.Default;
        CompetitionFormat format = Enum.IsDefined(source.CompetitionFormat)
            ? source.CompetitionFormat
            : CompetitionFormat.Solo;
        TeamRosterPolicy rosterPolicy = Enum.IsDefined(source.TeamRosterPolicy)
            ? source.TeamRosterPolicy
            : TeamRosterPolicy.CaptainsAndPlayers;
        RosterTransferPolicy transferPolicy = Enum.IsDefined(source.RosterTransferPolicy)
            ? source.RosterTransferPolicy
            : RosterTransferPolicy.Open;

        string label = (source.RegularDisplayLabel ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(label))
        {
            label = "Regular";
        }
        else if (label.Length > MaxRegularLabelLength)
        {
            label = label[..MaxRegularLabelLength].Trim();
        }

        return new LeagueSettingsDto(
            CompetitionFormat: format,
            TeamRosterPolicy: rosterPolicy,
            RosterTransferPolicy: transferPolicy,
            MaxTeamSize: Math.Clamp(source.MaxTeamSize, MinTeamSize, MaxAllowedTeamSize),
            LeagueAutoEnroll: source.LeagueAutoEnroll,
            AllowWalkInTeams: source.AllowWalkInTeams,
            AllowSoloInTeamLeague: source.AllowSoloInTeamLeague,
            AllowSubs: source.AllowSubs,
            RequireRegisteredAccount: source.RequireRegisteredAccount,
            RegularsEnabled: source.RegularsEnabled,
            RegularPercent: Math.Clamp(source.RegularPercent, MinRegularPercent, MaxRegularPercent),
            RegularWindowSize: Math.Clamp(source.RegularWindowSize, MinRegularWindowSize, MaxRegularWindowSize),
            RegularCountExhibitionGames: source.RegularCountExhibitionGames,
            RegularDisplayLabel: label,
            ShowRegularOnStage: source.ShowRegularOnStage,
            SeasonsEnabled: source.SeasonsEnabled);
    }

    public static string NormalizeSlug(string? requestedSlug, string fallbackName)
    {
        string raw = string.IsNullOrWhiteSpace(requestedSlug) ? fallbackName : requestedSlug;
        string lowered = raw.Trim().ToLowerInvariant();
        string dashed = NonSlugCharsRegex().Replace(lowered, "-");
        string collapsed = MultiDashRegex().Replace(dashed, "-").Trim('-');
        if (collapsed.Length > MaxSlugLength)
        {
            collapsed = collapsed[..MaxSlugLength].Trim('-');
        }

        return string.IsNullOrWhiteSpace(collapsed) ? "league" : collapsed;
    }

    public static string NormalizeName(string? name)
    {
        string trimmed = (name ?? string.Empty).Trim();
        return trimmed.Length > MaxLeagueNameLength ? trimmed[..MaxLeagueNameLength].Trim() : trimmed;
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlugCharsRegex();

    [GeneratedRegex("-+")]
    private static partial Regex MultiDashRegex();
}
