using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Game.Guessing;
using Musically.API.Game.Options;
using Musically.API.Security;

namespace Musically.Tests.Game;

public sealed class ConfigurableScoringTests
{
    [Fact]
    public void DecayCurves_ExposePlainEnglishDescriptions_AndExpectedShapes()
    {
        foreach (DecayCurve curve in Enum.GetValues<DecayCurve>())
        {
            Assert.True(ScoreCalculator.DecayCurves.ContainsKey(curve));
            Assert.False(string.IsNullOrWhiteSpace(ScoreCalculator.GetDecayCurveDescription(curve)));
        }

        ScoringRulesDto linear = new(MaxSongPoints: 1000, MinFloorPoints: 200, DecayCurve: DecayCurve.Linear);
        Assert.Equal(1000, ScoreCalculator.CalculatePoints(0, 60000, linear));
        Assert.Equal(600, ScoreCalculator.CalculatePoints(30000, 60000, linear));
        Assert.Equal(200, ScoreCalculator.CalculatePoints(60000, 60000, linear));

        ScoringRulesDto flat = linear with { DecayCurve = DecayCurve.Flat };
        Assert.Equal(1000, ScoreCalculator.CalculatePoints(0, 60000, flat));
        Assert.Equal(1000, ScoreCalculator.CalculatePoints(59999, 60000, flat));

        ScoringRulesDto stepped = linear with { DecayCurve = DecayCurve.Stepped };
        Assert.Equal(1000, ScoreCalculator.CalculatePoints(10000, 60000, stepped));
        Assert.Equal(736, ScoreCalculator.CalculatePoints(20000, 60000, stepped)); // 200 + 800 * 0.67
        Assert.Equal(464, ScoreCalculator.CalculatePoints(35000, 60000, stepped)); // 200 + 800 * 0.33
        Assert.Equal(200, ScoreCalculator.CalculatePoints(50000, 60000, stepped));

        ScoringRulesDto exponential = linear with { DecayCurve = DecayCurve.Exponential };
        Assert.Equal(1000, ScoreCalculator.CalculatePoints(0, 60000, exponential));
        Assert.Equal(400, ScoreCalculator.CalculatePoints(30000, 60000, exponential)); // 200 + 800 * 0.25
        Assert.Equal(200, ScoreCalculator.CalculatePoints(60000, 60000, exponential));
    }

    [Fact]
    public void TitlePointSharePercent_AppliesToDualTarget_AndAwardsFullPointsOnSingleTargetModes()
    {
        ScoringRulesDto rules = new(MaxSongPoints: 1000, MinFloorPoints: 0, TitlePointSharePercent: 70, DecayCurve: DecayCurve.Flat);

        Assert.Equal(700, ScoreCalculator.CalculatePartPoints(10000, 60000, RevealTarget.Title, rules, RequiredTargets.TitleAndArtist));
        Assert.Equal(300, ScoreCalculator.CalculatePartPoints(10000, 60000, RevealTarget.Artist, rules, RequiredTargets.TitleAndArtist));

        Assert.Equal(1000, ScoreCalculator.CalculatePartPoints(10000, 60000, RevealTarget.Title, rules, RequiredTargets.TitleOnly));
        Assert.Equal(1000, ScoreCalculator.CalculatePartPoints(10000, 60000, RevealTarget.Artist, rules, RequiredTargets.ArtistOnly));
        Assert.Equal(1000, ScoreCalculator.CalculatePartPoints(10000, 60000, RevealTarget.Title, rules, RequiredTargets.TitleOrArtist));
    }

    [Fact]
    public void CalculateRelativeGameScore_UsesConfiguredTargetRoundPoints()
    {
        Assert.Equal(500, ScoreCalculator.CalculateRelativeGameScore(1000, 1000, targetRoundPoints: 500));
        Assert.Equal(250, ScoreCalculator.CalculateRelativeGameScore(500, 1000, targetRoundPoints: 500));
        Assert.Equal(0, ScoreCalculator.CalculateRelativeGameScore(0, 1000, targetRoundPoints: 500));
    }

    [Fact]
    public void WrongGuessPenalty_ClampsRoundAndGameTotalsAtZero_AndReplaysDeterministically()
    {
        DateTimeOffset t0 = new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);
        SelectedTrack track = new(Guid.NewGuid(), "Hello World", "Hello World", "Sample Band", null, "local", "/media/1", 0, 60000);
        RoomOptionsDto options = GameRulesPresets.Classic.Options with
        {
            Scoring = GameRulesPresets.Classic.Options.Scoring with
            {
                WrongGuessPenalty = 250,
                DecayCurve = DecayCurve.Flat,
                MaxSongPoints = 1000
            }
        };

        RoomRuntimeState state = new("PEN1", Guid.NewGuid(), "Host", SecurityGuards.HashHostToken("ht"), 1, 1, options: options, createdAtUtc: t0);
        state.RecordAndApplyEvent(new RoomCreatedEvent(state.HostUserId, "Host", state.HostTokenHash, 1, 1, options, null, null, "local", null, [track.TrackId], [], [track]), t0);
        state.RecordAndApplyEvent(new PlayerJoinedEvent("sid-1", Guid.NewGuid(), null, "Tester", 0), t0);
        Guid roundId = Guid.NewGuid();
        state.RecordAndApplyEvent(new RoundStartedEvent(roundId, 1, 1, 1, track, 42), t0.AddSeconds(1));
        state.RecordAndApplyEvent(new PlaybackStartedEvent(roundId), t0.AddSeconds(2));

        // Wrong guess at 0 pts clamps cleanly at 0 (never negative)
        GuessEvaluationDecisions.EvaluateGuess(state, "sid-1", roundId, "totally wrong", t0.AddSeconds(3));
        RoomPlayerState player = state.PlayersBySessionId["sid-1"];
        Assert.Equal(0, player.CurrentRoundScore);
        Assert.Equal(0, player.TotalScore);

        // Solve Title (+500), then wrong guess (-250) -> 250
        GuessEvaluationDecisions.EvaluateGuess(state, "sid-1", roundId, "Hello World", t0.AddSeconds(6));
        Assert.Equal(500, player.TotalScore);
        GuessEvaluationDecisions.EvaluateGuess(state, "sid-1", roundId, "still wrong", t0.AddSeconds(9));
        Assert.Equal(250, player.CurrentRoundScore);
        Assert.Equal(250, player.TotalScore);

        // Replay produces identical penalized score
        RoomRuntimeState replayed = RoomEventStream.Replay(state.EventStream.Envelopes);
        Assert.Equal(250, replayed.PlayersBySessionId["sid-1"].TotalScore);
        Assert.Equal(250, replayed.PlayersBySessionId["sid-1"].CurrentRoundScore);
    }
}
