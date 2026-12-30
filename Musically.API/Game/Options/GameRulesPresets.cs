using Musically.API.Contracts;
using Musically.API.Game.Engine;

namespace Musically.API.Game.Options;

/// <summary>
/// [Layer 0] Metadata descriptor for a built-in <see cref="GameRulesPreset"/>.
/// </summary>
[EngineLayer(EngineTier.Feature)]
public sealed record GameRulesPresetDefinition(
    GameRulesPreset Preset,
    string Label,
    string Description,
    RoomOptionsDto Options);

/// <summary>
/// [Layer 0] Canonical built-in game rules presets, plain-English descriptions, and Custom detection.
/// </summary>
[EngineLayer(EngineTier.Feature, "Built-in game rules presets and plain-English descriptions")]
public static class GameRulesPresets
{
    public static readonly IReadOnlyDictionary<DecayCurve, string> DecayCurveDescriptions =
        new Dictionary<DecayCurve, string>
        {
            [DecayCurve.Linear] = "Points drop at a steady, even pace from start to finish.",
            [DecayCurve.Flat] = "Same points no matter when you answer during the song.",
            [DecayCurve.Stepped] = "Points drop in 4 clear steps every quarter of the song.",
            [DecayCurve.Exponential] = "Points drop faster early, rewarding quick guesses."
        };

    public static readonly GameRulesPresetDefinition Classic = new(
        GameRulesPreset.Classic,
        "Classic",
        "Balanced trivia with steady point decay, rare-letters-first hints, and standard typo forgiveness.",
        new RoomOptionsDto(
            Scoring: new ScoringRulesDto(
                ScoringMode: ScoringMode.Absolute,
                MaxSongPoints: 1000,
                MinFloorPoints: 150,
                TitlePointSharePercent: 50,
                DecayCurve: DecayCurve.Linear,
                WrongGuessPenalty: 0,
                RelativeRoundTargetPoints: 1000),
            Reveals: new RevealRulesDto(
                MaxRevealPercent: 100,
                InitialSilenceSeconds: 8,
                FinalRevealBufferSeconds: 4,
                RevealOrder: RevealOrder.RareFirst,
                RevealTargetMode: RevealTargetMode.SharedBag,
                ShowWordStructure: ShowWordStructure.SpacesAndPunctuation),
            Matching: new MatchingRulesDto(
                RequiredTargets: RequiredTargets.TitleAndArtist,
                WrongGuessCooldownMs: 1000,
                MaxGuessesPerSong: null,
                TypoTolerance: TypoTolerance.Standard,
                IgnoreLeadingThe: true,
                AllowAmpersandSwap: true,
                RequireFeaturedArtist: false,
                StripEditionTags: true),
            Pacing: new PacingRulesDto(
                AllowPlayerPass: false,
                EndSongEarlyMode: EndSongEarlyMode.AllSolved,
                EndSongEarlyThreshold: 100,
                LockRoomAfterStart: false,
                HideLiveScoresUntilSummary: false,
                ShowStageSolvers: true),
            AutoAdvanceEnabled: false,
            SummaryDurationMs: RoomRuntimeState.DefaultSummaryDurationMs,
            ScoreboardRevealIntervalMs: ScoreCalculator.DefaultRevealStepIntervalMs,
            Raffles: RaffleOptionsDto.CreateDefault(enabled: true)));

    public static readonly GameRulesPresetDefinition PartyCasual = new(
        GameRulesPreset.PartyCasual,
        "Party / Casual",
        "Forgiving spelling, helpful common-first letters, zero cooldown, and a Give Up button.",
        Classic.Options with
        {
            Scoring = Classic.Options.Scoring with
            {
                MinFloorPoints = 200
            },
            Reveals = Classic.Options.Reveals with
            {
                InitialSilenceSeconds = 4,
                RevealOrder = RevealOrder.CommonFirst
            },
            Matching = Classic.Options.Matching with
            {
                WrongGuessCooldownMs = 0,
                TypoTolerance = TypoTolerance.Forgiving
            },
            Pacing = Classic.Options.Pacing with
            {
                AllowPlayerPass = true
            }
        });

    public static readonly GameRulesPresetDefinition HardcorePurist = new(
        GameRulesPreset.HardcorePurist,
        "Hardcore Purist",
        "Audio-only with no letter hints, exact spelling, fast early point drop, and wrong-guess penalties.",
        Classic.Options with
        {
            Scoring = Classic.Options.Scoring with
            {
                MinFloorPoints = 0,
                DecayCurve = DecayCurve.Exponential,
                WrongGuessPenalty = 50
            },
            Reveals = Classic.Options.Reveals with
            {
                MaxRevealPercent = 0,
                InitialSilenceSeconds = 0
            },
            Matching = Classic.Options.Matching with
            {
                WrongGuessCooldownMs = 1500,
                TypoTolerance = TypoTolerance.Strict
            },
            Raffles = RaffleOptionsDto.CreateDefault(enabled: false)
        });

    public static readonly GameRulesPresetDefinition SpeedBlitz = new(
        GameRulesPreset.SpeedBlitz,
        "Speed Blitz",
        "Fast-paced rounds with quick word-start hints, early cutoff after 3 solvers, and auto-advance.",
        Classic.Options with
        {
            Scoring = Classic.Options.Scoring with
            {
                DecayCurve = DecayCurve.Exponential
            },
            Reveals = Classic.Options.Reveals with
            {
                InitialSilenceSeconds = 2,
                RevealOrder = RevealOrder.WordStartsFirst
            },
            Matching = Classic.Options.Matching with
            {
                WrongGuessCooldownMs = 500
            },
            Pacing = Classic.Options.Pacing with
            {
                AllowPlayerPass = true,
                EndSongEarlyMode = EndSongEarlyMode.FirstNSolvers,
                EndSongEarlyThreshold = 3,
                SongDurationSeconds = 30
            },
            AutoAdvanceEnabled = true,
            SummaryDurationMs = 5000
        });

    public static readonly IReadOnlyList<GameRulesPresetDefinition> All =
    [
        Classic,
        PartyCasual,
        HardcorePurist,
        SpeedBlitz
    ];

    public static string GetDecayCurveDescription(DecayCurve curve) =>
        ScoreCalculator.GetDecayCurveDescription(curve);

    /// <summary>
    /// Detects which built-in preset matches the Lobby-locked rule groups of <paramref name="options"/>,
    /// returning <see cref="GameRulesPreset.Custom"/> if any gameplay rule differs.
    /// Live AV/pacing settings (`Settings` tab) do not flip a preset to Custom.
    /// </summary>
    public static GameRulesPreset DetectPreset(RoomOptionsDto options)
    {
        ArgumentNullException.ThrowIfNull(options);
        RoomOptionsDto normalized = RoomOptionsNormalizer.NormalizeOptions(options);

        foreach (GameRulesPresetDefinition definition in All)
        {
            RoomOptionsDto target = definition.Options;
            if (normalized.Scoring == target.Scoring &&
                normalized.Reveals == target.Reveals &&
                normalized.Matching == target.Matching &&
                normalized.Pacing == target.Pacing)
            {
                return definition.Preset;
            }
        }

        return GameRulesPreset.Custom;
    }

    public static RoomOptionsDto GetPresetOptions(GameRulesPreset preset) =>
        preset switch
        {
            GameRulesPreset.Classic => Classic.Options,
            GameRulesPreset.PartyCasual => PartyCasual.Options,
            GameRulesPreset.HardcorePurist => HardcorePurist.Options,
            GameRulesPreset.SpeedBlitz => SpeedBlitz.Options,
            _ => Classic.Options
        };
}
