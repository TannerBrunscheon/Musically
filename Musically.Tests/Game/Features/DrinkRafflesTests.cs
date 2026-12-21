using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Game.Options;
using Musically.API.Game.Raffles;
using Musically.API.Game.Tick;
using Musically.API.Security;
using Musically.Tests.Infrastructure;

namespace Musically.Tests.Game;

public sealed class DrinkRafflesTests
{
    [Fact]
    public void Presets_EnableRafflesOnAllExceptHardcorePurist()
    {
        Assert.True(GameRulesPresets.Classic.Options.Raffles?.Enabled);
        Assert.True(GameRulesPresets.PartyCasual.Options.Raffles?.Enabled);
        Assert.True(GameRulesPresets.SpeedBlitz.Options.Raffles?.Enabled);
        Assert.False(GameRulesPresets.HardcorePurist.Options.Raffles?.Enabled);
    }

    [Fact]
    public void RuleEvaluator_LongestSuffixWins_TiesAwardAll_AndTeamIdMintsSongWinnerOnce()
    {
        Guid teamA = Guid.NewGuid();
        Guid p1 = Guid.NewGuid();
        Guid p2 = Guid.NewGuid();
        Guid p3 = Guid.NewGuid();
        Guid p4 = Guid.NewGuid();

        RafflePlayerSongContext[] players =
        [
            new("s1", p1, "Alice", SongScore: 1111, SubmittedRealGuess: true, IsTopSongScorer: true, TeamId: teamA),
            new("s2", p2, "Bob", SongScore: 1111, SubmittedRealGuess: true, IsTopSongScorer: true, TeamId: teamA),
            new("s3", p3, "Carol", SongScore: 511, SubmittedRealGuess: true, IsTopSongScorer: false, TeamId: null),
            new("s4", p4, "Dan", SongScore: 0, SubmittedRealGuess: false, IsTopSongScorer: false, TeamId: null)
        ];

        IReadOnlyList<RaffleTicketAwardCandidate> awards =
            RaffleRuleEvaluator.EvaluateSong(RaffleOptionsDto.CreateDefault(enabled: true), 1, 1, players);

        // Participation: Alice, Bob, Carol (Dan passed with no guess -> 0)
        Assert.Equal(3, awards.Count(a => a.RuleKey == RaffleOptionsDto.RuleSongParticipation));

        // Song winner: minted ONCE for Team A (not twice for Alice + Bob)
        RaffleTicketAwardCandidate winnerAward = Assert.Single(awards, a => a.RuleKey == RaffleOptionsDto.RuleSongWinner);
        Assert.Equal(teamA, winnerAward.TeamId);

        // Default score pattern rules: "11" is Score Includes (contains), "111" is Score Ends In (suffix)
        RaffleTicketAwardCandidate[] suffixAwards = awards
            .Where(a => a.RuleKey == RaffleOptionsDto.RuleSongScoreSuffix)
            .ToArray();
        RaffleTicketAwardCandidate[] containsAwards = awards
            .Where(a => a.RuleKey == RaffleOptionsDto.RuleSongScoreContains)
            .ToArray();
        Assert.Equal(11, suffixAwards.Single(a => a.PublicPlayerId == p1).TicketCount);
        Assert.Equal(11, suffixAwards.Single(a => a.PublicPlayerId == p2).TicketCount);
        Assert.Equal(1, containsAwards.Single(a => a.PublicPlayerId == p3).TicketCount);
        Assert.DoesNotContain(suffixAwards, a => a.PublicPlayerId == p4);
        Assert.DoesNotContain(containsAwards, a => a.PublicPlayerId == p4);
    }

    [Fact]
    public void ScoreContainsRule_MatchesDigitsAnywhereInScore_WithLongestMatchPrecedence()
    {
        RaffleOptionsDto options = new(
            Enabled: true,
            Rules:
            [
                new(RaffleOptionsDto.RuleSongScoreContains, Enabled: true, TicketsAwarded: 1, Suffix: "11", Priority: 10),
                new(RaffleOptionsDto.RuleSongScoreContains, Enabled: true, TicketsAwarded: 5, Suffix: "112", Priority: 20)
            ]);

        Guid p1 = Guid.NewGuid();
        Guid p2 = Guid.NewGuid();
        Guid p3 = Guid.NewGuid();

        RafflePlayerSongContext[] players =
        [
            new("s1", p1, "Alice", SongScore: 1120, SubmittedRealGuess: true, IsTopSongScorer: true),
            new("s2", p2, "Bob", SongScore: 1199, SubmittedRealGuess: true, IsTopSongScorer: false),
            new("s3", p3, "Carol", SongScore: 840, SubmittedRealGuess: true, IsTopSongScorer: false)
        ];

        IReadOnlyList<RaffleTicketAwardCandidate> awards = RaffleRuleEvaluator.EvaluateSong(options, 1, 1, players);
        Assert.Equal(5, awards.Single(a => a.PublicPlayerId == p1).TicketCount);
        Assert.Equal(1, awards.Single(a => a.PublicPlayerId == p2).TicketCount);
        Assert.DoesNotContain(awards, a => a.PublicPlayerId == p3);
    }

    [Fact]
    public void DrawLifecycle_HidesWinnerWhileSpinning_PausesAutoAdvance_VoidKeepsEligible_HandOutExcludes()
    {
        DateTimeOffset now = new(2026, 12, 20, 22, 0, 0, TimeSpan.Zero);
        Guid hostId = Guid.NewGuid();
        RoomRuntimeState state = new("RAFF", hostId, "Host", SecurityGuards.HashHostToken("host-tok"), 2)
        {
            Options = GameRulesPresets.Classic.Options with { AutoAdvanceEnabled = true, ScoreboardRevealIntervalMs = 1500 }
        };
        state.DisplayConnectionIds.Add("conn-stage");
        state.HostConnectionIds.Add("conn-host");

        RoomPlayerState alice = new()
        {
            PlayerSessionId = "sid-a",
            PublicPlayerId = Guid.NewGuid(),
            DisplayName = "Alice"
        };
        alice.ConnectionIds.Add("conn-a");
        state.PlayersBySessionId[alice.PlayerSessionId] = alice;

        state.RecordAndApplyEvent(new RoundStartedEvent(
            Guid.NewGuid(), 1, 1, 1,
            new SelectedTrack(Guid.NewGuid(), "T", "T", "A", null, "local", "/media/1", 0, 30000),
            42), now);
        state.GuessAttemptsBySessionId[alice.PlayerSessionId] = 1;
        alice.CurrentSongScore = 800;
        state.RecordAndApplyEvent(new RoundCompletedEvent(state.CurrentRound!.RoundId, 1, 1, RoomStatus.SongSummary, true), now);

        // Mint tickets
        IReadOnlyList<MintedRaffleTicketRecord> minted =
            RaffleDecisions.MintTicketsForCompletedSong(state, state.CurrentRound.RoundId, 1, 1, now);
        Assert.Equal(2, minted.Count); // 1 participation + 1 winner

        // Idempotent second call mints nothing
        Assert.Empty(RaffleDecisions.MintTicketsForCompletedSong(state, state.CurrentRound.RoundId, 1, 1, now));

        // Start draw -> Spinning hides winner & pauses AutoAdvance
        RaffleDrawPublicDto spinning = RaffleDecisions.DecideDrawTicket(state, now, forcedWinnerIndex: 0);
        Assert.Equal(RaffleDrawStatus.Spinning, spinning.Status);
        Assert.Null(spinning.WinningTicketNumber);
        Assert.Null(spinning.WinnerDisplayName);
        Assert.True(state.Raffles.IsDrawBlockingAutoAdvance);

        state.ScoreboardRevealCompleted = true;
        state.ScoreboardRevealCompletedAtUtc = now.AddSeconds(-30);
        Assert.IsType<DeferSummaryAction>(SummaryTickDecisions.EvaluateSummaryTick(state, now.AddSeconds(1)).Value);

        // Advance past 3.5s spin -> reveals winner on PendingClaim
        RaffleDrawPublicDto? revealed = RaffleDecisions.EvaluateDrawSpinTick(state, now.AddMilliseconds(3500));
        Assert.NotNull(revealed);
        Assert.Equal(RaffleDrawStatus.PendingClaim, revealed.Status);
        Assert.NotNull(revealed.WinningTicketNumber);
        Assert.Equal("Alice", revealed.WinnerDisplayName);

        // Voiding ticket keeps player eligible (not excluded)
        RaffleDrawPublicDto voided = RaffleDecisions.DecideVoidDraw(state, now.AddSeconds(4));
        Assert.Equal(RaffleDrawStatus.Voided, voided.Status);
        Assert.Empty(state.Raffles.ExcludedPlayerIds);

        // Draw again, claim, hand out -> excludes player
        RaffleDrawPublicDto draw2 = RaffleDecisions.DecideDrawTicket(state, now.AddSeconds(5), forcedWinnerIndex: 0);
        RaffleDrawPublicDto revealed2 = RaffleDecisions.EvaluateDrawSpinTick(state, now.AddSeconds(9))!;
        RaffleDrawPublicDto claimed = RaffleDecisions.DecideClaimTicket(state, "sid-a", revealed2.WinningTicketNumber!.Value, now.AddSeconds(10));
        Assert.Equal(RaffleDrawStatus.Claimed, claimed.Status);
        Assert.True(state.Raffles.IsDrawBlockingAutoAdvance);

        RaffleDrawPublicDto resolved = RaffleDecisions.DecideMarkHandedOut(state, now.AddSeconds(11));
        Assert.Equal(RaffleDrawStatus.HandedOut, resolved.Status);
        Assert.Contains(alice.PublicPlayerId, state.Raffles.ExcludedPlayerIds);
        Assert.False(state.Raffles.IsDrawBlockingAutoAdvance);
        Assert.NotNull(draw2);
    }

    [Fact]
    public void SnapshotRoundTrip_PreservesRaffleTicketsExclusionsAndActiveDraw()
    {
        DateTimeOffset now = new(2026, 12, 20, 22, 0, 0, TimeSpan.Zero);
        RoomRuntimeState state = new("RSNP", Guid.NewGuid(), "Host", SecurityGuards.HashHostToken("host-tok"), 1);
        Guid pid = Guid.NewGuid();
        state.Raffles.Tickets.Add(new RaffleTicketEntry
        {
            TicketNumber = 7,
            PlayerSessionId = "sid-1",
            PublicPlayerId = pid,
            DisplayName = "Alice",
            RuleKey = RaffleOptionsDto.RuleSongWinner,
            ReasonLabel = "R1 S1 Winner",
            GameRoundNumber = 1,
            SongNumber = 1,
            Status = RaffleTicketStatus.Active
        });
        state.Raffles.NextTicketNumber = 8;
        state.Raffles.ExcludedPlayerIds.Add(Guid.NewGuid());
        state.Raffles.MintedSongKeys.Add("1:1:abc");

        string json = RoomSnapshotMapper.Serialize(RoomSnapshotMapper.Capture(state));
        RoomRuntimeSnapshot restoredSnap = RoomSnapshotMapper.Deserialize(json);
        RoomRuntimeState restored = RoomSnapshotMapper.Restore(restoredSnap, 0, []);

        Assert.Single(restored.Raffles.Tickets);
        Assert.Equal(7, restored.Raffles.Tickets[0].TicketNumber);
        Assert.Equal(8, restored.Raffles.NextTicketNumber);
        Assert.Single(restored.Raffles.ExcludedPlayerIds);
        Assert.Contains("1:1:abc", restored.Raffles.MintedSongKeys);
    }
}
