using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Game.Shared;
using Musically.API.Game.Teams;
using Musically.API.Game.Theme;

namespace Musically.Tests.Game;

public sealed class ThemeRoundTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 21, 18, 0, 0, TimeSpan.Zero);

    private static RoomRuntimeState CreateRoomWithPlan(
        Guid hostId,
        bool isThemeRound = true,
        string? playlistName = "90s One-Hit Wonders",
        string? secretAnswer = null,
        ScoringMode scoringMode = ScoringMode.Absolute,
        ThemeRulesDto? themeRules = null,
        bool rafflesEnabled = true)
    {
        RoomOptionsDto options = new(
            Scoring: new ScoringRulesDto(ScoringMode: scoringMode),
            Reveals: new RevealRulesDto(),
            Matching: new MatchingRulesDto(),
            Pacing: new PacingRulesDto(),
            Raffles: RaffleOptionsDto.CreateDefault(enabled: rafflesEnabled),
            Theme: themeRules ?? ThemeRulesDto.Default);

        RoomRuntimeState state = new(
            "THM001",
            hostId,
            "Host",
            Musically.API.Security.SecurityGuards.HashHostToken("tok"),
            totalRounds: 1,
            songsPerRound: 2,
            createdAtUtc: BaseTime,
            options: options);
        state.PlayersBySessionId.Clear();
        state.RoundPlans.Add(new RoomRoundPlanState
        {
            GameRoundNumber = 1,
            ProviderType = "local",
            PlaylistName = playlistName,
            ConfiguredSongsCount = 2,
            EffectiveSongsCount = 2,
            IsThemeRound = isThemeRound,
            SecretThemeAnswer = secretAnswer
        });
        state.CurrentGameRoundNumber = 1;
        state.CurrentSongNumber = 1;
        state.HydrateRecoveredStatus(RoomStatus.Playing);
        return state;
    }

    private static RoomPlayerState AddPlayer(RoomRuntimeState state, string sid, string name)
    {
        RoomPlayerState player = new()
        {
            PlayerSessionId = sid,
            PublicPlayerId = Guid.NewGuid(),
            DisplayName = name,
            IsConnected = true,
            LastSeenUtc = BaseTime
        };
        state.PlayersBySessionId[sid] = player;
        return player;
    }

    [Fact]
    public void PlaylistPrivacy_ScrubsNonHostSnapshotAndSummary_WhileHostSeesName()
    {
        Guid hostId = Guid.NewGuid();
        RoomRuntimeState state = CreateRoomWithPlan(hostId, isThemeRound: false, playlistName: "Secret Vinyl");
        AddPlayer(state, "p-1", "Alice");

        RoomSyncSnapshotDto playerSnap = state.BuildSyncSnapshot("p-1", includeHostPlayback: false, BaseTime);
        RoomSyncSnapshotDto hostSnap = state.BuildSyncSnapshot(null, includeHostPlayback: true, BaseTime);
        (SummaryDetailsDto preview, _) = state.BuildDualScoreboards(SummaryKind.Song, RoomStatus.SongSummary, null);

        Assert.Null(playerSnap.RoundPlaylistName);
        Assert.NotNull(playerSnap.RoundPlans);
        Assert.Null(playerSnap.RoundPlans[0].PlaylistName);
        Assert.Equal("Secret Vinyl", hostSnap.RoundPlaylistName);
        Assert.Null(preview.RoundPlaylistName);
    }

    [Fact]
    public void Authoring_RejectsRaffleTickets_WhenDrinkRafflesDisabled_AndRejectsStartedRound()
    {
        Guid hostId = Guid.NewGuid();
        RoomRuntimeState state = CreateRoomWithPlan(hostId, isThemeRound: false, rafflesEnabled: false);

        // Started round rejects any Theme settings change
        Assert.Throws<InvalidOperationException>(() =>
            ThemeDecisions.DecideUpdateRoundThemeConfig(
                state,
                hostId,
                "tok",
                1,
                new RoundThemeConfigDto(true, "Summer Hits", ThemeRevealTiming.EndOfRound, ThemeRewardType.BonusPoints),
                BaseTime));

        // Unstarted round still rejects RaffleTickets when Drink Raffles are disabled
        state.HydrateRecoveredStatus(RoomStatus.Lobby);
        state.CurrentGameRoundNumber = 0;
        Assert.Throws<InvalidOperationException>(() =>
            ThemeDecisions.DecideUpdateRoundThemeConfig(
                state,
                hostId,
                "tok",
                1,
                new RoundThemeConfigDto(true, "Summer Hits", ThemeRevealTiming.EndOfRound, ThemeRewardType.RaffleTickets),
                BaseTime));
    }

    [Fact]
    public void Guessing_MultiWinner_CloseOnSolve_AndEndOfRoundOnlyUndo()
    {
        Guid hostId = Guid.NewGuid();
        RoomRuntimeState state = CreateRoomWithPlan(
            hostId,
            playlistName: "Movie Soundtracks",
            themeRules: new ThemeRulesDto(
                HidePlaylistNames: true,
                DefaultRewardType: ThemeRewardType.BonusPoints,
                DefaultBonusPoints: 500,
                DefaultRaffleTickets: 1,
                RevealTiming: ThemeRevealTiming.EndOfRound,
                CloseThemeGuessesOnSolve: true));
        RoomPlayerState alice = AddPlayer(state, "p-alice", "Alice");
        RoomPlayerState bob = AddPlayer(state, "p-bob", "Bob");

        ThemeGuessDto g1 = ThemeDecisions.DecideSubmitThemeGuess(state, "p-alice", "Movies", BaseTime);
        ThemeGuessDto g2 = ThemeDecisions.DecideSubmitThemeGuess(state, "p-bob", "Film Scores", BaseTime.AddSeconds(2));

        // 1 guess per player per song enforced
        Assert.Throws<InvalidOperationException>(() =>
            ThemeDecisions.DecideSubmitThemeGuess(state, "p-alice", "Second Guess", BaseTime.AddSeconds(3)));

        // FIFO ordering preserved
        IReadOnlyList<ThemeGuessDto> fifo = state.Theme.GetGuessesForRound(1);
        Assert.Equal([g1.GuessId, g2.GuessId], fifo.Select(g => g.GuessId));

        // Select first winner => closes /play input, does NOT reveal on /stage under EndOfRound
        ThemeDecisions.DecideSelectThemeWinner(state, hostId, "tok", g1.GuessId, BaseTime.AddSeconds(5));
        RoundThemeStateDto afterFirst = state.Theme.BuildRoundThemeStateDto(state, 1)!;
        Assert.False(afterFirst.GuessesOpen);
        Assert.True(afterFirst.HasAnyWinner);
        Assert.Null(afterFirst.RevealedThemeAnswer);
        Assert.Equal(500, alice.TotalScore);

        // New player guesses blocked while closed, but Host can still select multiple already-submitted guesses
        ThemeDecisions.DecideSelectThemeWinner(state, hostId, "tok", g2.GuessId, BaseTime.AddSeconds(6));
        Assert.Equal(500, bob.TotalScore);

        // Undo works under EndOfRound
        ThemeDecisions.DecideUnselectThemeWinner(state, hostId, "tok", g1.GuessId, BaseTime.AddSeconds(7));
        Assert.Equal(0, alice.TotalScore);
        Assert.Equal(500, bob.TotalScore);

        // Entering RoundSummary reveals EndOfRound answer
        state.HydrateRecoveredStatus(RoomStatus.RoundSummary);
        RoundThemeStateDto summaryTheme = state.Theme.BuildRoundThemeStateDto(state, 1)!;
        Assert.Equal("Movie Soundtracks", summaryTheme.RevealedThemeAnswer);

        // Undo blocked when RevealTiming is OnSolve
        state.RoundPlans[0].ThemeRevealTimingOverride = ThemeRevealTiming.OnSolve;
        Assert.Throws<InvalidOperationException>(() =>
            ThemeDecisions.DecideUnselectThemeWinner(state, hostId, "tok", g2.GuessId, BaseTime.AddSeconds(8)));
    }

    [Fact]
    public void TeamsAndRelative_DeduplicatesTeamBonus_AndAddsOnTopOfRelativeRollup()
    {
        Guid hostId = Guid.NewGuid();
        RoomRuntimeState state = CreateRoomWithPlan(
            hostId,
            playlistName: "Road Trip",
            scoringMode: ScoringMode.Relative,
            themeRules: new ThemeRulesDto(
                DefaultBonusPoints: 500,
                RevealTiming: ThemeRevealTiming.OnSolve));
        state.MatchSettings = new MatchEventSettingsDto(CompetitionFormat.Teams, MaxTeamSize: 4);
        AddPlayer(state, "p-alice", "Alice");
        AddPlayer(state, "p-bob", "Bob");

        state.HydrateRecoveredStatus(RoomStatus.Lobby);
        RoomTeamDto team = TeamDecisions.DecideCreateTeam(state, "p-alice", "Van Life", BaseTime);
        TeamDecisions.DecideJoinTeam(state, "p-bob", team.TeamCode, BaseTime);
        state.HydrateRecoveredStatus(RoomStatus.Playing);

        state.TeamsById[team.TeamId].SongScoresByKey["1:1"] = 800;

        ThemeGuessDto g1 = ThemeDecisions.DecideSubmitThemeGuess(state, "p-alice", "Road Trip", BaseTime);
        ThemeGuessDto g2 = ThemeDecisions.DecideSubmitThemeGuess(state, "p-bob", "Roadtrip", BaseTime.AddSeconds(1));

        ThemeDecisions.DecideSelectThemeWinner(state, hostId, "tok", g1.GuessId, BaseTime.AddSeconds(2));
        ThemeDecisions.DecideSelectThemeWinner(state, hostId, "tok", g2.GuessId, BaseTime.AddSeconds(3));

        // Team bonus deduplicated to 500 (not 1000) and added ON TOP of 1000 Relative rollup => 1500
        Assert.Equal(500, state.TeamsById[team.TeamId].ThemeBonusByRound[1]);
        Assert.Equal(1500, TeamScoringHelper.ComputeTeamGameTotal(state, team.TeamId, 1));

        // OnSolve reveals immediately
        Assert.Equal("Road Trip", state.Theme.BuildRoundThemeStateDto(state, 1)!.RevealedThemeAnswer);

        // Snapshot round-trip preserves theme guesses & team bonus
        RoomRuntimeSnapshot snap = RoomSnapshotMapper.Deserialize(RoomSnapshotMapper.Serialize(RoomSnapshotMapper.Capture(state)));
        RoomRuntimeState restored = RoomSnapshotMapper.Restore(snap, snapshotSeq: 10, tailEvents: []);
        Assert.Equal(2, restored.Theme.Guesses.Count);
        Assert.Equal(500, restored.TeamsById[team.TeamId].ThemeBonusByRound[1]);
    }
}
