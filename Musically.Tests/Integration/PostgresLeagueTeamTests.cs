using Dapper;
using Musically.API.Contracts;
using Musically.API.Persistence.Leagues;
using Musically.API.Persistence.Leagues.Postgres;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests.Integration;

[Collection(nameof(PostgresPersistenceCollection))]
public sealed class PostgresLeagueTeamTests(PostgresDatabaseFixture db)
{
    [Fact]
    public async Task PersistentTeams_EnforceJoinCodeVisibilityMaxSizeTransferAndArchiveConfirmation()
    {
        if (db.DataSource is null)
        {
            return;
        }

        Guid adminId = Guid.NewGuid();
        Guid aliceId = Guid.NewGuid();
        Guid bobId = Guid.NewGuid();
        Guid carolId = Guid.NewGuid();
        string suffix = adminId.ToString("N")[..8];

        await using (NpgsqlConnection conn = await db.DataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO users (user_id, logto_subject, display_name)
                VALUES
                    (@AdminId, @AdminSub, @AdminName),
                    (@AliceId, @AliceSub, @AliceName),
                    (@BobId, @BobSub, @BobName),
                    (@CarolId, @CarolSub, @CarolName);
                """,
                new
                {
                    AdminId = adminId, AdminSub = $"a-{suffix}", AdminName = $"Admin_{suffix}",
                    AliceId = aliceId, AliceSub = $"al-{suffix}", AliceName = $"Alice_{suffix}",
                    BobId = bobId, BobSub = $"b-{suffix}", BobName = $"Bob_{suffix}",
                    CarolId = carolId, CarolSub = $"c-{suffix}", CarolName = $"Carol_{suffix}"
                });
        }

        PostgresLeagueStore leagueStore = new(db.DataSource);
        PostgresLeagueTeamStore teamStore = new(db.DataSource);

        LeagueDetailDto league = await leagueStore.CreateLeagueAsync(
            adminId,
            "Team League Test",
            $"team-league-{suffix}",
            LeagueSettingsDto.Default with { CompetitionFormat = CompetitionFormat.Teams, MaxTeamSize = 2 },
            new RoomOptionsDto());

        LeagueTeamDto teamA = await teamStore.CreateTeamAsync(league.LeagueId, "Alpha", aliceId, $"A{suffix[..5]}".ToUpperInvariant());
        LeagueTeamDto teamB = await teamStore.CreateTeamAsync(league.LeagueId, "Beta", null, $"B{suffix[..5]}".ToUpperInvariant());

        // Non-member cannot see join_code; member & admin can
        IReadOnlyList<LeagueTeamDto> outsiderView = await teamStore.ListTeamsAsync(league.LeagueId, carolId, viewerIsAdmin: false);
        Assert.Null(outsiderView.Single(t => t.TeamId == teamA.TeamId).JoinCode);

        IReadOnlyList<LeagueTeamDto> memberView = await teamStore.ListTeamsAsync(league.LeagueId, aliceId, viewerIsAdmin: false);
        Assert.NotNull(memberView.Single(t => t.TeamId == teamA.TeamId).JoinCode);

        // Bob joins Alpha (now full at 2/2)
        TeamJoinResult bobJoin = await teamStore.JoinTeamByCodeAsync(league.LeagueId, teamA.JoinCode!, bobId, 2, RosterTransferPolicy.Open);
        Assert.Equal(TeamJoinStatus.Joined, bobJoin.Status);

        // Carol blocked by MaxTeamSize
        TeamJoinResult carolFull = await teamStore.JoinTeamByCodeAsync(league.LeagueId, teamA.JoinCode!, carolId, 2, RosterTransferPolicy.Open);
        Assert.Equal(TeamJoinStatus.TeamFull, carolFull.Status);

        // AdminApprovalRequired blocks switching from Alpha to Beta
        TeamJoinResult blockedTransfer = await teamStore.JoinTeamByCodeAsync(league.LeagueId, teamB.JoinCode!, bobId, 2, RosterTransferPolicy.AdminApprovalRequired);
        Assert.Equal(TeamJoinStatus.TransferRequiresApproval, blockedTransfer.Status);

        // Open transfer moves Bob from Alpha to Beta
        TeamJoinResult openTransfer = await teamStore.JoinTeamByCodeAsync(league.LeagueId, teamB.JoinCode!, bobId, 2, RosterTransferPolicy.Open);
        Assert.Equal(TeamJoinStatus.Joined, openTransfer.Status);

        // Alice is now the last member of Alpha -> requires confirmation before archive
        TeamLeaveResult needsConfirm = await teamStore.LeaveTeamAsync(league.LeagueId, teamA.TeamId, aliceId, confirmArchive: false);
        Assert.Equal(TeamLeaveStatus.ArchiveConfirmationRequired, needsConfirm.Status);

        TeamLeaveResult confirmed = await teamStore.LeaveTeamAsync(league.LeagueId, teamA.TeamId, aliceId, confirmArchive: true);
        Assert.Equal(TeamLeaveStatus.Left, confirmed.Status);
        Assert.True(confirmed.TeamArchived);

        // Archived team is hidden from active list but row still preserved in DB
        IReadOnlyList<LeagueTeamDto> remaining = await teamStore.ListTeamsAsync(league.LeagueId, adminId, viewerIsAdmin: true);
        Assert.DoesNotContain(remaining, t => t.TeamId == teamA.TeamId);
    }
}
