using System.Security.Cryptography;
using System.Text;
using Dapper;
using Musically.API.Contracts;
using Musically.API.Persistence.Leagues;
using Musically.API.Persistence.Leagues.Postgres;
using Musically.Tests.Infrastructure;
using Npgsql;

namespace Musically.Tests.Integration;

public sealed class PostgresLeagueTests(PostgresDatabaseFixture db) : IClassFixture<PostgresDatabaseFixture>
{
    [Fact]
    public async Task LeagueLifecycle_SettingsRulesInvitesAndExactLookup_WorkEndToEnd()
    {
        if (db.DataSource is null)
        {
            return;
        }

        Guid ownerId = Guid.NewGuid();
        Guid hostId = Guid.NewGuid();
        string suffix = ownerId.ToString("N")[..8];
        string ownerName = $"Owner_{suffix}";
        string hostName = $"CoHost_{suffix}";
        string hostEmail = $"cohost_{suffix}@example.com";
        string slug = $"taproom-{suffix}";

        await using (NpgsqlConnection conn = await db.DataSource.OpenConnectionAsync())
        {
            await conn.ExecuteAsync(
                """
                INSERT INTO users (user_id, external_provider, external_subject, display_name, email)
                VALUES
                    (@OwnerId, 'logto', @OwnerSub, @OwnerName, @OwnerEmail),
                    (@HostId, 'logto', @HostSub, @HostName, @HostEmail);
                """,
                new
                {
                    OwnerId = ownerId,
                    OwnerSub = $"sub-owner-{suffix}",
                    OwnerName = ownerName,
                    OwnerEmail = $"owner_{suffix}@example.com",
                    HostId = hostId,
                    HostSub = $"sub-host-{suffix}",
                    HostName = hostName,
                    HostEmail = hostEmail
                });
        }

        PostgresLeagueStore leagueStore = new(db.DataSource);
        PostgresLeagueInviteStore inviteStore = new(db.DataSource);

        LeagueDetailDto created = await leagueStore.CreateLeagueAsync(
            ownerId,
            "Taproom Tuesday",
            slug,
            LeagueSettingsDto.Default with { CompetitionFormat = CompetitionFormat.Teams, RegularPercent = 40 },
            new RoomOptionsDto());

        Assert.Equal(LeagueMemberRole.Admin, created.CurrentUserRole);
        Assert.Equal(CompetitionFormat.Teams, created.Settings.CompetitionFormat);
        Assert.True(created.Settings.LeagueAutoEnroll);

        // Exact-match lookup finds by username or email, never substring
        LeagueHostLookupDto? miss = await leagueStore.LookupUserExactAsync("CoHost_");
        Assert.Null(miss);

        LeagueHostLookupDto? byEmail = await leagueStore.LookupUserExactAsync(hostEmail);
        Assert.NotNull(byEmail);
        Assert.Equal(hostId, byEmail!.UserId);
        Assert.Equal(hostName, byEmail.DisplayName);

        // One-time SHA-256 invite lifecycle
        string rawToken = $"tok-{Guid.NewGuid():N}";
        string tokenHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken))).ToLowerInvariant();
        LeagueHostInviteDto invite = await inviteStore.CreateInviteAsync(
            created.LeagueId,
            tokenHash,
            hostEmail,
            ownerId,
            DateTimeOffset.UtcNow.AddDays(7));
        Assert.Null(invite.AcceptedAtUtc);

        InviteAcceptResult accepted = await inviteStore.AcceptInviteAsync(tokenHash, hostId);
        Assert.Equal(InviteAcceptStatus.Accepted, accepted.Status);
        Assert.Equal(slug, accepted.LeagueSlug);

        InviteAcceptResult reused = await inviteStore.AcceptInviteAsync(tokenHash, hostId);
        Assert.Equal(InviteAcceptStatus.AlreadyUsed, reused.Status);

        LeagueMemberRole? role = await leagueStore.GetMemberRoleAsync(created.LeagueId, hostId);
        Assert.Equal(LeagueMemberRole.Host, role);

        // Revoked invite cannot be accepted
        string revokedRaw = $"rev-{Guid.NewGuid():N}";
        string revokedHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(revokedRaw))).ToLowerInvariant();
        LeagueHostInviteDto toRevoke = await inviteStore.CreateInviteAsync(
            created.LeagueId,
            revokedHash,
            null,
            ownerId,
            DateTimeOffset.UtcNow.AddDays(7));
        Assert.True(await inviteStore.RevokeInviteAsync(created.LeagueId, toRevoke.InviteId));
        InviteAcceptResult revokedResult = await inviteStore.AcceptInviteAsync(revokedHash, hostId);
        Assert.Equal(InviteAcceptStatus.Revoked, revokedResult.Status);

        // Updating settings and default rules persists cleanly
        LeagueDetailDto? updated = await leagueStore.UpdateSettingsAsync(
            created.LeagueId,
            "Taproom Trivia Updated",
            created.Settings with { RegularDisplayLabel = "VIP", LeagueAutoEnroll = false },
            ownerId);
        Assert.NotNull(updated);
        Assert.Equal("VIP", updated!.Settings.RegularDisplayLabel);
        Assert.False(updated.Settings.LeagueAutoEnroll);
        Assert.Equal("Taproom Trivia Updated", updated.Name);

        // Owner cannot be removed; co-host can
        Assert.False(await leagueStore.RemoveHostMemberAsync(created.LeagueId, ownerId));
        Assert.True(await leagueStore.RemoveHostMemberAsync(created.LeagueId, hostId));
    }
}
