using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Game.Raffles;
using Musically.API.Game.Shared;
using Musically.API.Game.Teams;

namespace Musically.Tests.Game;

public sealed class TeamsModeTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 21, 16, 0, 0, TimeSpan.Zero);

    private static RoomRuntimeState CreateLobbyRoom(
        Guid? hostId = null,
        ScoringMode scoringMode = ScoringMode.Absolute)
    {
        RoomRuntimeState state = new(
            "TEAM01",
            hostId ?? Guid.NewGuid(),
            "Host",
            "host-hash",
            totalRounds: 2,
            songsPerRound: 2,
            scoringMode: scoringMode,
            createdAtUtc: BaseTime);
        state.PlayersBySessionId.Clear();
        return state;
    }

    private static RoomPlayerState AddPlayer(
        RoomRuntimeState state,
        string sessionId,
        string name,
        Guid? userId = null)
    {
        RoomPlayerState player = new()
        {
            PlayerSessionId = sessionId,
            PublicPlayerId = Guid.NewGuid(),
            UserId = userId,
            DisplayName = name,
            IsConnected = true,
            LastSeenUtc = BaseTime
        };
        state.PlayersBySessionId[sessionId] = player;
        return player;
    }

    [Fact]
    public void MatchSettings_LobbyCreateJoinLeaveSwitch_AndTeamsToSoloClear()
    {
        Guid hostId = Guid.NewGuid();
        RoomRuntimeState state = CreateLobbyRoom(hostId);
        state.HostTokenHash = Musically.API.Security.SecurityGuards.HashHostToken("tok");
        RoomPlayerState alice = AddPlayer(state, "p-alice", "Alice");
        RoomPlayerState bob = AddPlayer(state, "p-bob", "Bob");
        RoomPlayerState charlie = AddPlayer(state, "p-charlie", "Charlie");

        MatchEventSettingsDto updated = TeamDecisions.DecideUpdateMatchSettings(
            state,
            hostId,
            "tok",
            new MatchEventSettingsDto(CompetitionFormat.Teams, MaxTeamSize: 2, EventTitle: "  Trivia Night  "),
            BaseTime);
        Assert.Equal(CompetitionFormat.Teams, updated.CompetitionFormat);
        Assert.Equal(2, updated.MaxTeamSize);
        Assert.Equal("Trivia Night", updated.EventTitle);

        RoomTeamDto teamA = TeamDecisions.DecideCreateTeam(state, "p-alice", "Table One", BaseTime);
        Assert.Equal(4, teamA.TeamCode.Length);
        Assert.Equal(teamA.TeamId, alice.TeamId);

        RoomTeamDto joined = TeamDecisions.DecideJoinTeam(state, "p-bob", teamA.TeamCode.ToLowerInvariant(), BaseTime);
        Assert.Equal(2, joined.MemberCount);
        Assert.Equal(teamA.TeamId, bob.TeamId);

        // MaxTeamSize = 2 enforced
        Assert.Throws<InvalidOperationException>(() =>
            TeamDecisions.DecideJoinTeam(state, "p-charlie", teamA.TeamCode, BaseTime));

        // Leave removes membership; switching Teams -> Solo clears remaining teams
        TeamDecisions.DecideLeaveTeam(state, "p-bob", BaseTime);
        Assert.Null(bob.TeamId);

        TeamDecisions.DecideUpdateMatchSettings(
            state,
            hostId,
            "tok",
            new MatchEventSettingsDto(CompetitionFormat.Solo),
            BaseTime);
        Assert.Empty(state.TeamsById);
        Assert.Null(alice.TeamId);
    }

    [Fact]
    public void MatchSettings_ShowTeamMembersOnStage_RemainsMutableAfterRound1Starts()
    {
        Guid hostId = Guid.NewGuid();
        RoomRuntimeState state = CreateLobbyRoom(hostId);
        state.HostTokenHash = Musically.API.Security.SecurityGuards.HashHostToken("tok");
        state.MatchSettings = new MatchEventSettingsDto(
            CompetitionFormat.Teams,
            MaxTeamSize: 6,
            ShowTeamMembersOnStage: true);
        state.HydrateRecoveredStatus(RoomStatus.Playing);
        state.CurrentGameRoundNumber = 1;

        MatchEventSettingsDto toggled = TeamDecisions.DecideUpdateMatchSettings(
            state,
            hostId,
            "tok",
            state.MatchSettings with { ShowTeamMembersOnStage = false },
            BaseTime);
        Assert.False(toggled.ShowTeamMembersOnStage);
        Assert.False(state.MatchSettings.ShowTeamMembersOnStage);

        Assert.Throws<InvalidOperationException>(() =>
            TeamDecisions.DecideUpdateMatchSettings(
                state,
                hostId,
                "tok",
                state.MatchSettings with { MaxTeamSize = 4 },
                BaseTime));
    }

    [Fact]
    public void TeamScoring_MaxPerSong_RoundSum_AdjustPlayerScore_AndRelativeEntityRanking()
    {
        RoomRuntimeState state = CreateLobbyRoom(scoringMode: ScoringMode.Relative);
        state.MatchSettings = new MatchEventSettingsDto(CompetitionFormat.Teams, MaxTeamSize: 4);
        RoomPlayerState alice = AddPlayer(state, "p-alice", "Alice");
        RoomPlayerState bob = AddPlayer(state, "p-bob", "Bob");
        RoomPlayerState solo = AddPlayer(state, "p-solo", "SoloSam");

        RoomTeamDto team = TeamDecisions.DecideCreateTeam(state, "p-alice", "Rockstars", BaseTime);
        TeamDecisions.DecideJoinTeam(state, "p-bob", team.TeamCode, BaseTime);

        // Song 1: Alice = 900, Bob = 600 => Team song 1 = 900; Solo = 450
        state.CurrentGameRoundNumber = 1;
        state.CurrentSongNumber = 1;
        alice.CurrentSongScore = 900;
        bob.CurrentSongScore = 600;
        solo.CurrentSongScore = 450;
        solo.CurrentRoundScore = 450;
        solo.TotalScore = 450;
        TeamScoringHelper.SnapshotCurrentSongTeamMaxScores(state, 1, 1);

        // Song 2: Alice = 300, Bob = 800 => Team song 2 = 800 => Round 1 sum = 1,700
        state.CurrentSongNumber = 2;
        alice.CurrentSongScore = 300;
        bob.CurrentSongScore = 800;
        solo.CurrentSongScore = 400;
        solo.CurrentRoundScore = 850;
        solo.TotalScore = 850;
        TeamScoringHelper.SnapshotCurrentSongTeamMaxScores(state, 1, 2);

        Assert.Equal(1700, TeamScoringHelper.ComputeTeamRoundTotal(state, team.TeamId, 1));
        // Relative: Team is #1 entity => 1,000 pts; Solo is 850/1700 => 500 pts
        Assert.Equal(1000, TeamScoringHelper.ComputeTeamGameTotal(state, team.TeamId, 1));

        // AdjustPlayerScore applies to team round total as well
        RoomControlEventApplier.ApplyScoreAdjusted(
            state,
            new ScoreAdjustedEvent(alice.PublicPlayerId, alice.PlayerSessionId, 1, 100, 1300, true, true, "bonus", Guid.NewGuid()));
        Assert.Equal(1800, TeamScoringHelper.ComputeTeamRoundTotal(state, team.TeamId, 1));

        // Preview strips nested TeamMembers for SignalR payload budget; Full keeps TeamMembers
        (SummaryDetailsDto preview, RoomScoreboardsDto full) = state.BuildDualScoreboards(
            SummaryKind.Round,
            RoomStatus.RoundSummary,
            song: null);

        Assert.Equal(2, preview.PrimaryTop.Count);
        Assert.All(preview.PrimaryTop, row => Assert.Null(row.TeamMembers));
        PlayerSummaryDto fullTeamRow = Assert.Single(full.SecondaryLeaderboard, r => r.IsTeam);
        Assert.Equal(team.TeamId, fullTeamRow.PlayerId);
        Assert.Equal(2, fullTeamRow.TeamMembers!.Count);
    }

    [Fact]
    public void Raffles_SongWinnerMintsOncePerTeam_AndWinExcludesEntireTeam()
    {
        RoomRuntimeState state = CreateLobbyRoom();
        state.MatchSettings = new MatchEventSettingsDto(CompetitionFormat.Teams, MaxTeamSize: 4);
        state.Options = state.Options with
        {
            Raffles = new RaffleOptionsDto(
                Enabled: true,
                Rules:
                [
                    new RaffleRuleConfigDto("song_winner", true, 1, Priority: 0),
                    new RaffleRuleConfigDto("song_participation", true, 1, Priority: 1)
                ])
        };

        RoomPlayerState alice = AddPlayer(state, "p-alice", "Alice");
        RoomPlayerState bob = AddPlayer(state, "p-bob", "Bob");
        RoomTeamDto team = TeamDecisions.DecideCreateTeam(state, "p-alice", "Winners", BaseTime);
        TeamDecisions.DecideJoinTeam(state, "p-bob", team.TeamCode, BaseTime);

        // Both teammates tie for top song score
        alice.CurrentSongScore = 900;
        bob.CurrentSongScore = 900;
        state.GuessAttemptsBySessionId["p-alice"] = 1;
        state.GuessAttemptsBySessionId["p-bob"] = 1;

        IReadOnlyList<MintedRaffleTicketRecord> minted =
            RaffleDecisions.MintTicketsForCompletedSong(state, Guid.NewGuid(), 1, 1, BaseTime);

        Assert.Equal(1, minted.Count(t => t.RuleKey == "song_winner"));
        Assert.Equal(2, minted.Count(t => t.RuleKey == "song_participation"));
        Assert.All(minted, t => Assert.Equal(team.TeamId, t.TeamId));

        // When one ticket resolves as winner, entire team enters ExcludedTeamIds
        state.Raffles.ExcludedTeamIds.Add(team.TeamId);
        Assert.Empty(state.Raffles.GetEligibleTickets(state));
    }

    [Fact]
    public void SnapshotRoundTrip_PreservesMatchSettingsAndTeams_AndRequireRegisteredAccountBlocksGuests()
    {
        RoomRuntimeState state = CreateLobbyRoom();
        state.MatchSettings = new MatchEventSettingsDto(
            CompetitionFormat.Teams,
            MaxTeamSize: 5,
            EventTitle: "Venue Cup",
            RequireRegisteredAccount: true);
        RoomPlayerState alice = AddPlayer(state, "p-alice", "Alice", Guid.NewGuid());
        RoomTeamDto team = TeamDecisions.DecideCreateTeam(state, "p-alice", "Legends", BaseTime);
        state.TeamsById[team.TeamId].SongScoresByKey["1:1"] = 750;

        string json = RoomSnapshotMapper.Serialize(RoomSnapshotMapper.Capture(state));
        RoomRuntimeSnapshot restoredSnap = RoomSnapshotMapper.Deserialize(json);
        RoomRuntimeState restored = RoomSnapshotMapper.Restore(restoredSnap, snapshotSeq: 5, tailEvents: []);

        Assert.Equal(CompetitionFormat.Teams, restored.MatchSettings.CompetitionFormat);
        Assert.Equal("Venue Cup", restored.MatchSettings.EventTitle);
        Assert.True(restored.MatchSettings.RequireRegisteredAccount);
        Assert.Equal(team.TeamId, restored.PlayersBySessionId[alice.PlayerSessionId].TeamId);
        Assert.Equal(750, restored.TeamsById[team.TeamId].SongScoresByKey["1:1"]);

        // Guest blocked when RequireRegisteredAccount = true
        Assert.Throws<InvalidOperationException>(() =>
            LifecycleDecisions.DecideJoinPlayer(
                restored,
                new PlayerJoinDirectoryResult("TEAM01", Guid.NewGuid(), 0, 1),
                "p-guest",
                userId: null,
                "Guest",
                "conn-g",
                BaseTime));
    }
}
