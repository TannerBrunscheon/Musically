using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Game.Guessing;
using Musically.API.Game.Options;
using Musically.API.Security;

namespace Musically.Tests.Game;

public sealed class ConfigurableMatchingTests
{
    [Fact]
    public void TypoTolerance_StrictStandardForgiving_EnforcesExpectedEditDistances()
    {
        Assert.False(GuessMatcher.IsMatch("hella", "hello", new MatchingRulesDto(TypoTolerance: TypoTolerance.Strict)));
        Assert.True(GuessMatcher.IsMatch("hello", "hello", new MatchingRulesDto(TypoTolerance: TypoTolerance.Strict)));

        Assert.True(GuessMatcher.IsMatch("hella", "hello", new MatchingRulesDto(TypoTolerance: TypoTolerance.Standard)));
        Assert.False(GuessMatcher.IsMatch("hxlla", "hello", new MatchingRulesDto(TypoTolerance: TypoTolerance.Standard)));

        Assert.True(GuessMatcher.IsMatch("hxlla", "hello", new MatchingRulesDto(TypoTolerance: TypoTolerance.Forgiving)));
    }

    [Fact]
    public void NormalizationToggles_ControlLeadingThe_Ampersand_AndFeaturedArtist()
    {
        Assert.True(GuessMatcher.IsMatch("Beatles", "The Beatles", new MatchingRulesDto(IgnoreLeadingThe: true)));
        Assert.False(GuessMatcher.IsMatch("Beatles", "The Beatles", new MatchingRulesDto(IgnoreLeadingThe: false, TypoTolerance: TypoTolerance.Strict)));

        Assert.True(GuessMatcher.IsMatch("Simon and Garfunkel", "Simon & Garfunkel", new MatchingRulesDto(AllowAmpersandSwap: true)));
        Assert.False(GuessMatcher.IsMatch("Simon and Garfunkel", "Simon & Garfunkel", new MatchingRulesDto(AllowAmpersandSwap: false, TypoTolerance: TypoTolerance.Strict)));

        Assert.True(GuessMatcher.IsArtistMatch("Daft Punk", "Daft Punk feat. Pharrell", new MatchingRulesDto(RequireFeaturedArtist: false)));
        Assert.False(GuessMatcher.IsArtistMatch("Daft Punk", "Daft Punk feat. Pharrell", new MatchingRulesDto(RequireFeaturedArtist: true, TypoTolerance: TypoTolerance.Strict)));
        Assert.True(GuessMatcher.IsArtistMatch("Daft Punk feat. Pharrell", "Daft Punk feat. Pharrell", new MatchingRulesDto(RequireFeaturedArtist: true, TypoTolerance: TypoTolerance.Strict)));
    }

    [Fact]
    public void RequiredTargets_TitleOnly_HidesArtistMask_AndAwardsFullPoints()
    {
        DateTimeOffset t0 = new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);
        SelectedTrack track = new(Guid.NewGuid(), "Night Drive", "Night Drive", "Synth Band", null, "local", "/media/1", 0, 60000);
        RoomOptionsDto options = GameRulesPresets.Classic.Options with
        {
            Scoring = GameRulesPresets.Classic.Options.Scoring with { DecayCurve = DecayCurve.Flat },
            Matching = GameRulesPresets.Classic.Options.Matching with { RequiredTargets = RequiredTargets.TitleOnly }
        };

        RoomRuntimeState state = CreateActiveRoom(options, track, t0, out Guid roundId);

        Assert.NotEmpty(state.GetCurrentTitleMask()!);
        Assert.Equal(string.Empty, state.GetCurrentArtistMask());

        GuessDecisionResult result = GuessEvaluationDecisions.EvaluateGuess(state, "sid-1", roundId, "Night Drive", t0.AddSeconds(5));
        if (result.Outcome is not GuessAcceptedOutcome accepted)
        {
            Assert.Fail($"Expected GuessAcceptedOutcome, got {result.Outcome}");
            return;
        }
        Assert.True(accepted.FullySolved);
        Assert.Equal(1000, accepted.PointsAwarded);
        Assert.True(state.HaveAllActivePlayersSolved());
    }

    [Fact]
    public void MaxGuessesPerSong_LocksOutPlayer_AndCountsAsDoneForEarlyEnd()
    {
        DateTimeOffset t0 = new(2026, 12, 20, 18, 0, 0, TimeSpan.Zero);
        SelectedTrack track = new(Guid.NewGuid(), "Night Drive", "Night Drive", "Synth Band", null, "local", "/media/1", 0, 60000);
        RoomOptionsDto options = GameRulesPresets.Classic.Options with
        {
            Matching = GameRulesPresets.Classic.Options.Matching with
            {
                MaxGuessesPerSong = 2,
                WrongGuessCooldownMs = 0
            }
        };

        RoomRuntimeState state = CreateActiveRoom(options, track, t0, out Guid roundId);

        GuessEvaluationDecisions.EvaluateGuess(state, "sid-1", roundId, "wrong one", t0.AddSeconds(3));
        Assert.False(state.IsPlayerDoneWithCurrentSong("sid-1"));

        GuessEvaluationDecisions.EvaluateGuess(state, "sid-1", roundId, "wrong two", t0.AddSeconds(4));
        Assert.True(state.HasPlayerReachedMaxGuesses("sid-1"));
        Assert.True(state.HaveAllActivePlayersSolved());

        GuessDecisionResult lockedOut = GuessEvaluationDecisions.EvaluateGuess(state, "sid-1", roundId, "Night Drive", t0.AddSeconds(5));
        if (lockedOut.Outcome is not GuessRejectedOutcome rej)
        {
            Assert.Fail($"Expected GuessRejectedOutcome, got {lockedOut.Outcome}");
            return;
        }
        Assert.Equal("MaxGuessesReached", rej.Reason);

        RoomRuntimeState replayed = RoomEventStream.Replay(state.EventStream.Envelopes);
        Assert.True(replayed.HasPlayerReachedMaxGuesses("sid-1"));
    }

    private static RoomRuntimeState CreateActiveRoom(RoomOptionsDto options, SelectedTrack track, DateTimeOffset t0, out Guid roundId)
    {
        RoomRuntimeState state = new("MAT1", Guid.NewGuid(), "Host", SecurityGuards.HashHostToken("ht"), 1, 1, options: options, createdAtUtc: t0);
        state.RecordAndApplyEvent(new RoomCreatedEvent(state.HostUserId, "Host", state.HostTokenHash, 1, 1, options, null, null, "local", null, [track.TrackId], [], [track]), t0);
        state.RecordAndApplyEvent(new PlayerJoinedEvent("sid-1", Guid.NewGuid(), null, "Player1", 0), t0);
        roundId = Guid.NewGuid();
        state.RecordAndApplyEvent(new RoundStartedEvent(roundId, 1, 1, 1, track, 42), t0.AddSeconds(1));
        state.RecordAndApplyEvent(new PlaybackStartedEvent(roundId), t0.AddSeconds(2));
        return state;
    }
}
