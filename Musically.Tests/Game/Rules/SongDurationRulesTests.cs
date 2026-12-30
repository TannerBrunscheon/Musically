using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Game.Flow;
using Musically.API.Game.Options;
using Musically.API.Game.Shared;
using Musically.API.Game.Theme;
using Musically.API.Security;

namespace Musically.Tests.Game;

public sealed class SongDurationRulesTests
{
    [Theory]
    [InlineData(5, 15)]
    [InlineData(15, 15)]
    [InlineData(30, 30)]
    [InlineData(60, 60)]
    [InlineData(90, 90)]
    [InlineData(150, 90)]
    public void NormalizePacingRules_ClampsSongDurationSeconds(int input, int expected)
    {
        PacingRulesDto normalized = RoomOptionsNormalizer.NormalizePacingRules(
            new PacingRulesDto(SongDurationSeconds: input));

        Assert.Equal(expected, normalized.SongDurationSeconds);
    }

    [Theory]
    [InlineData(60000, 30, 30000)]
    [InlineData(20000, 60, 20000)]
    [InlineData(0, 45, 45000)]
    [InlineData(90000, 120, 90000)]
    [InlineData(90000, 5, 15000)]
    public void ResolveEffectiveSongDurationMs_CapsToTrackDurationWhenShorter(
        int trackDurationMs,
        int configuredSeconds,
        int expectedMs)
    {
        int effective = RoomOptionsNormalizer.ResolveEffectiveSongDurationMs(trackDurationMs, configuredSeconds);

        Assert.Equal(expectedMs, effective);
    }

    [Fact]
    public void GameRulesPresets_SpeedBlitzUses30Seconds_AndDetectPresetDetectsCustomOnDurationChange()
    {
        Assert.Equal(60, GameRulesPresets.Classic.Options.Pacing.SongDurationSeconds);
        Assert.Equal(30, GameRulesPresets.SpeedBlitz.Options.Pacing.SongDurationSeconds);
        Assert.Equal(GameRulesPreset.SpeedBlitz, GameRulesPresets.DetectPreset(GameRulesPresets.SpeedBlitz.Options));

        RoomOptionsDto modified = GameRulesPresets.Classic.Options with
        {
            Pacing = GameRulesPresets.Classic.Options.Pacing with { SongDurationSeconds = 45 }
        };
        Assert.Equal(GameRulesPreset.Custom, GameRulesPresets.DetectPreset(modified));
    }

    [Fact]
    public void DecideUpdateRoundSongDuration_UpdatesUnstartedRound_AndLocksStartedRound()
    {
        Guid hostId = Guid.NewGuid();
        string hostToken = SecurityGuards.GenerateHostToken();
        DateTimeOffset now = new(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);

        RoomRuntimeState state = new(
            "DUR1",
            hostId,
            "Host",
            SecurityGuards.HashHostToken(hostToken),
            totalRounds: 2);
        state.RoundPlans.Add(new RoomRoundPlanState { GameRoundNumber = 1, ConfiguredSongsCount = 2, EffectiveSongsCount = 2, PlayedSongsCount = 1 });
        state.RoundPlans.Add(new RoomRoundPlanState { GameRoundNumber = 2, ConfiguredSongsCount = 2, EffectiveSongsCount = 2, PlayedSongsCount = 0 });

        int? updated = ThemeDecisions.DecideUpdateRoundSongDuration(state, hostId, hostToken, 2, 120, now);
        Assert.Equal(90, updated);
        Assert.Equal(90, state.GetRoundPlan(2)!.SongDurationSecondsOverride);

        int? cleared = ThemeDecisions.DecideUpdateRoundSongDuration(state, hostId, hostToken, 2, null, now);
        Assert.Null(cleared);
        Assert.Null(state.GetRoundPlan(2)!.SongDurationSecondsOverride);

        Assert.Throws<InvalidOperationException>(() =>
            ThemeDecisions.DecideUpdateRoundSongDuration(state, hostId, hostToken, 1, 30, now));
    }

    [Fact]
    public void DecideCommitStartedRound_StampsEffectiveDurationFromRoundOverrideOntoEventAndRoundConfig()
    {
        Guid hostId = Guid.NewGuid();
        string hostToken = SecurityGuards.GenerateHostToken();
        DateTimeOffset now = new(2026, 12, 29, 18, 0, 0, TimeSpan.Zero);

        RoomRuntimeState state = new(
            "DUR2",
            hostId,
            "Host",
            SecurityGuards.HashHostToken(hostToken),
            totalRounds: 1,
            options: GameRulesPresets.Classic.Options)
        {
            IsStartingRound = true,
            ActiveStartGeneration = 1
        };
        state.RoundPlans.Add(new RoomRoundPlanState
        {
            GameRoundNumber = 1,
            ConfiguredSongsCount = 1,
            EffectiveSongsCount = 1,
            SongDurationSecondsOverride = 25
        });

        SelectedTrack track = new(
            Guid.NewGuid(),
            "Test Song",
            "Test Song",
            "Test Artist",
            null,
            "local",
            "/media/demo",
            0,
            60000);
        StartedRoundRecord started = new(Guid.NewGuid(), "DUR2", 1, 1, 42, "____ ____", track, 1, 1, 1);
        StartRoundPreparation prep = new(1, 1, 1, "local", null, null, 1);

        CommitStartedRoundDispatch dispatch = GameFlowDecisions.DecideCommitStartedRound(
            state, hostId, hostToken, started, track, prep, now);

        Assert.Equal(25000, dispatch.RoundConfig.DurationMs);
        Assert.Equal(25000, state.CurrentRound!.DurationMs);
    }
}
