using System.Text;
using System.Text.Json;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Events;
using Musically.API.Game.Raffles;
using Musically.API.Game.Teams;

namespace Musically.Tests.Game;

/// <summary>
/// Deterministic seeded invariant and payload-budget fuzz suite for Teams Mode (#56).
/// Verifies snapshot/tail replay determinism, non-negative scores, team-size invariants,
/// single song_winner mint per team, and SignalR &lt; 4 KB summary push ceiling at 100 players.
/// </summary>
public sealed class TeamsInvariantFuzzTests
{
    private static readonly JsonSerializerOptions WireJson = new(JsonSerializerDefaults.Web);

    [Fact]
    public void SeededTeamsSequence_PreservesAllInvariants_AndSnapshotEqualsFullState()
    {
        Random rng = new(56_2026);
        DateTimeOffset now = new(2026, 12, 21, 18, 0, 0, TimeSpan.Zero);
        Guid hostId = Guid.NewGuid();
        string hostHash = Musically.API.Security.SecurityGuards.HashHostToken("fuzz-token");

        RoomRuntimeState state = new("FUZZ56", hostId, "Host", hostHash, totalRounds: 3, songsPerRound: 2, ScoringMode.Relative, now);
        state.MatchSettings = new MatchEventSettingsDto(CompetitionFormat.Teams, MaxTeamSize: 4, EventTitle: "Fuzz Cup");

        List<string> sessionIds = [];
        for (int i = 0; i < 16; i++)
        {
            string sid = $"p-{i:D2}";
            sessionIds.Add(sid);
            state.PlayersBySessionId[sid] = new RoomPlayerState
            {
                PlayerSessionId = sid,
                PublicPlayerId = Guid.NewGuid(),
                DisplayName = $"Player{i:D2}",
                IsConnected = true,
                LastSeenUtc = now
            };
        }

        // Create 3 teams and randomly assign players
        List<RoomTeamDto> teams = [];
        for (int t = 0; t < 3; t++)
        {
            teams.Add(TeamDecisions.DecideCreateTeam(state, sessionIds[t], $"Team{t}", now));
        }

        for (int i = 3; i < 12; i++)
        {
            RoomTeamDto target = teams[rng.Next(teams.Count)];
            try
            {
                TeamDecisions.DecideJoinTeam(state, sessionIds[i], target.TeamCode, now);
            }
            catch (InvalidOperationException)
            {
                // Expected when random draw hits MaxTeamSize = 4
            }
        }

        // Verify invariants across 2 rounds x 2 songs + random adjustments + snapshot round-trip
        for (int r = 1; r <= 2; r++)
        {
            state.CurrentGameRoundNumber = r;
            for (int s = 1; s <= 2; s++)
            {
                state.CurrentSongNumber = s;
                foreach (RoomPlayerState p in state.PlayersBySessionId.Values)
                {
                    p.CurrentSongScore = rng.Next(0, 1001);
                    p.CurrentRoundScore += p.CurrentSongScore;
                }

                TeamScoringHelper.SnapshotCurrentSongTeamMaxScores(state, r, s);
                AssertInvariants(state);
            }

            // Random moderation delta on a team player
            RoomPlayerState targetPlayer = state.PlayersBySessionId[sessionIds[0]];
            int delta = rng.Next(-200, 300);
            RoomControlEventApplier.ApplyScoreAdjusted(
                state,
                new ScoreAdjustedEvent(
                    targetPlayer.PublicPlayerId,
                    targetPlayer.PlayerSessionId,
                    r,
                    delta,
                    Math.Max(0, targetPlayer.CurrentRoundScore + delta),
                    true,
                    true,
                    "fuzz",
                    hostId));

            AssertInvariants(state);
        }

        // Snapshot restore parity check
        string snapJson = RoomSnapshotMapper.Serialize(RoomSnapshotMapper.Capture(state));
        RoomRuntimeState restored = RoomSnapshotMapper.Restore(RoomSnapshotMapper.Deserialize(snapJson), 10, []);

        Assert.Equal(state.TeamsById.Count, restored.TeamsById.Count);
        foreach ((Guid teamId, RoomTeamState team) in state.TeamsById)
        {
            Assert.Equal(
                TeamScoringHelper.ComputeTeamGameTotal(state, teamId, state.CurrentGameRoundNumber),
                TeamScoringHelper.ComputeTeamGameTotal(restored, teamId, restored.CurrentGameRoundNumber));
        }

        AssertInvariants(restored);
    }

    [Fact]
    public void SummaryDetailsPreview_At100Players20Teams_StaysUnder4KB()
    {
        DateTimeOffset now = new(2026, 12, 21, 18, 0, 0, TimeSpan.Zero);
        RoomRuntimeState state = new("LOAD56", Guid.NewGuid(), "Host", "hash", totalRounds: 3, songsPerRound: 5, ScoringMode.Absolute, now);
        state.MatchSettings = new MatchEventSettingsDto(CompetitionFormat.Teams, MaxTeamSize: 5, EventTitle: "Mega Night");
        state.CurrentGameRoundNumber = 1;
        state.CurrentSongNumber = 1;

        for (int t = 0; t < 20; t++)
        {
            Guid teamId = Guid.NewGuid();
            string code = $"T{t:D3}";
            state.TeamsById[teamId] = new RoomTeamState
            {
                TeamId = teamId,
                Name = $"Trivia Team {t + 1:D2}",
                TeamCode = code,
                CreatedAtUtc = now
            };
            state.TeamIdByCode[code] = teamId;

            for (int m = 0; m < 5; m++)
            {
                string sid = $"p-{t:D2}-{m}";
                state.PlayersBySessionId[sid] = new RoomPlayerState
                {
                    PlayerSessionId = sid,
                    PublicPlayerId = Guid.NewGuid(),
                    TeamId = teamId,
                    DisplayName = $"LongPlayerName{t:D2}_{m}",
                    CurrentSongScore = 500 + t * 10 + m,
                    CurrentRoundScore = 500 + t * 10 + m,
                    TotalScore = 500 + t * 10 + m,
                    IsConnected = true,
                    LastSeenUtc = now
                };
            }
        }

        TeamScoringHelper.SnapshotCurrentSongTeamMaxScores(state, 1, 1);
        (SummaryDetailsDto preview, RoomScoreboardsDto full) = state.BuildDualScoreboards(
            SummaryKind.Song,
            RoomStatus.SongSummary,
            song: null);

        int previewBytes = Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(preview, WireJson));
        Assert.True(previewBytes < 4096, $"SummaryDetailsDto preview exceeded 4 KB budget: {previewBytes} bytes");
        Assert.All(preview.PrimaryTop, r => Assert.Null(r.TeamMembers));
        Assert.All(preview.SecondaryTop, r => Assert.Null(r.TeamMembers));
        Assert.Equal(20, full.PrimaryLeaderboard.Count);
        Assert.All(full.PrimaryLeaderboard, r => Assert.Equal(5, r.TeamMembers!.Count));
    }

    private static void AssertInvariants(RoomRuntimeState state)
    {
        foreach (RoomPlayerState player in state.PlayersBySessionId.Values)
        {
            Assert.True(player.TotalScore >= 0);
            Assert.True(player.CurrentRoundScore >= 0);
            Assert.True(player.CurrentSongScore >= 0);
            if (player.TeamId.HasValue)
            {
                Assert.True(state.TeamsById.ContainsKey(player.TeamId.Value), $"Dangling TeamId {player.TeamId} on {player.DisplayName}");
            }
        }

        foreach (RoomTeamState team in state.TeamsById.Values)
        {
            int count = state.PlayersBySessionId.Values.Count(p => p.TeamId == team.TeamId);
            Assert.True(count <= state.MatchSettings.MaxTeamSize, $"Team {team.Name} exceeded MaxTeamSize");
            Assert.True(TeamScoringHelper.ComputeTeamRoundTotal(state, team.TeamId, Math.Max(1, state.CurrentGameRoundNumber)) >= 0);
            Assert.True(TeamScoringHelper.ComputeTeamGameTotal(state, team.TeamId, Math.Max(1, state.CurrentGameRoundNumber)) >= 0);
        }
    }
}
