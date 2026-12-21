using Musically.API.Contracts;
using Musically.API.Game.Options;

namespace Musically.Tests.Game;

public sealed class GameRulesPresetsTests
{
    [Fact]
    public void AllBuiltInPresets_AreDetectable_AndHavePlainEnglishDescriptions()
    {
        Assert.Equal(4, GameRulesPresets.All.Count);

        foreach (GameRulesPresetDefinition preset in GameRulesPresets.All)
        {
            Assert.False(string.IsNullOrWhiteSpace(preset.Label));
            Assert.False(string.IsNullOrWhiteSpace(preset.Description));
            Assert.Equal(preset.Preset, GameRulesPresets.DetectPreset(preset.Options));
        }

        foreach (DecayCurve curve in Enum.GetValues<DecayCurve>())
        {
            Assert.False(string.IsNullOrWhiteSpace(GameRulesPresets.GetDecayCurveDescription(curve)));
        }
    }

    [Fact]
    public void DetectPreset_ReturnsCustom_WhenAnyLobbyLockedRuleChanges()
    {
        RoomOptionsDto modified = GameRulesPresets.Classic.Options with
        {
            Scoring = GameRulesPresets.Classic.Options.Scoring with
            {
                WrongGuessPenalty = 25
            }
        };

        Assert.Equal(GameRulesPreset.Custom, GameRulesPresets.DetectPreset(modified));
    }

    [Fact]
    public void DetectPreset_IgnoresLiveSettingsChanges()
    {
        RoomOptionsDto withLiveSettingsChanged = GameRulesPresets.Classic.Options with
        {
            AutoAdvanceEnabled = true,
            SummaryDurationMs = 7000,
            ScoreboardRevealIntervalMs = 2000
        };

        Assert.Equal(GameRulesPreset.Classic, GameRulesPresets.DetectPreset(withLiveSettingsChanged));
    }

    [Fact]
    public void BuiltInPresets_MatchApprovedValues()
    {
        Assert.Equal(10000, GameRulesPresets.Classic.Options.SummaryDurationMs);
        Assert.Equal(DecayCurve.Linear, GameRulesPresets.Classic.Options.Scoring.DecayCurve);
        Assert.Equal(8, GameRulesPresets.Classic.Options.Reveals.InitialSilenceSeconds);

        Assert.Equal(TypoTolerance.Forgiving, GameRulesPresets.PartyCasual.Options.Matching.TypoTolerance);
        Assert.Equal(RevealOrder.CommonFirst, GameRulesPresets.PartyCasual.Options.Reveals.RevealOrder);
        Assert.Equal(0, GameRulesPresets.PartyCasual.Options.Matching.WrongGuessCooldownMs);
        Assert.True(GameRulesPresets.PartyCasual.Options.Pacing.AllowPlayerPass);

        Assert.Equal(0, GameRulesPresets.HardcorePurist.Options.Reveals.MaxRevealPercent);
        Assert.Equal(TypoTolerance.Strict, GameRulesPresets.HardcorePurist.Options.Matching.TypoTolerance);
        Assert.Equal(50, GameRulesPresets.HardcorePurist.Options.Scoring.WrongGuessPenalty);

        Assert.Equal(RevealOrder.WordStartsFirst, GameRulesPresets.SpeedBlitz.Options.Reveals.RevealOrder);
        Assert.Equal(EndSongEarlyMode.FirstNSolvers, GameRulesPresets.SpeedBlitz.Options.Pacing.EndSongEarlyMode);
        Assert.Equal(3, GameRulesPresets.SpeedBlitz.Options.Pacing.EndSongEarlyThreshold);
        Assert.True(GameRulesPresets.SpeedBlitz.Options.AutoAdvanceEnabled);
        Assert.Equal(5000, GameRulesPresets.SpeedBlitz.Options.SummaryDurationMs);
    }
}
