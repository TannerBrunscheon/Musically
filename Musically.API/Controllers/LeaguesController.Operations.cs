using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Musically.API.Auth;
using Musically.API.Contracts;
using Musically.API.Game;
using Musically.API.Game.Leagues;
using Musically.API.Persistence.Leagues;
using Npgsql;

namespace Musically.API.Controllers;

public sealed partial class LeaguesController
{
    private async Task<LeagueDetailOutcome> ExecuteCreateLeagueAsync(CreateLeagueRequest request, CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueMissingUserClaim();
        }

        string name = LeagueSettingsNormalizer.NormalizeName(request.Name);
        if (string.IsNullOrWhiteSpace(name))
        {
            return new LeagueValidationError("invalid_name", "League name is required.");
        }

        string slug = LeagueSettingsNormalizer.NormalizeSlug(request.Slug, name);
        LeagueSettingsDto settings = LeagueSettingsNormalizer.Normalize(request.Settings);
        RoomOptionsDto rules = RoomOptionsNormalizer.NormalizeOptions(request.DefaultRules ?? new RoomOptionsDto());

        try
        {
            return await leagueStore.CreateLeagueAsync(userId, name, slug, settings, rules, ct);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            return new LeagueSlugConflict($"Slug '{slug}' is already in use.");
        }
        catch (InvalidOperationException ex)
        {
            return new LeagueSlugConflict(ex.Message);
        }
    }

    private async Task<LeagueDetailOutcome> ExecuteUpdateSettingsAsync(
        string slug,
        UpdateLeagueSettingsRequest request,
        CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueMissingUserClaim();
        }

        LeagueDetailDto? existing = await leagueStore.GetBySlugAsync(slug, userId, ct);
        if (existing is null)
        {
            return new LeagueNotFound();
        }

        if (existing.CurrentUserRole != LeagueMemberRole.Admin)
        {
            return new LeagueForbidden();
        }

        string? normalizedName = request.Name is not null ? LeagueSettingsNormalizer.NormalizeName(request.Name) : null;
        if (normalizedName is not null && string.IsNullOrWhiteSpace(normalizedName))
        {
            return new LeagueValidationError("invalid_name", "League name cannot be empty.");
        }

        LeagueSettingsDto settings = LeagueSettingsNormalizer.Normalize(request.Settings ?? existing.Settings);
        LeagueDetailDto? updated = await leagueStore.UpdateSettingsAsync(existing.LeagueId, normalizedName, settings, userId, ct);
        return updated is null ? new LeagueNotFound() : updated;
    }

    private async Task<LeagueDetailOutcome> ExecuteUpdateDefaultRulesAsync(
        string slug,
        UpdateLeagueDefaultRulesRequest request,
        CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueMissingUserClaim();
        }

        LeagueDetailDto? existing = await leagueStore.GetBySlugAsync(slug, userId, ct);
        if (existing is null)
        {
            return new LeagueNotFound();
        }

        if (existing.CurrentUserRole != LeagueMemberRole.Admin)
        {
            return new LeagueForbidden();
        }

        if (request.DefaultRules is null)
        {
            return new LeagueValidationError("invalid_rules", "Default rules payload is required.");
        }

        LeagueDetailDto? updated = await leagueStore.UpdateDefaultRulesAsync(existing.LeagueId, request.DefaultRules, userId, ct);
        return updated is null ? new LeagueNotFound() : updated;
    }

    private async Task<LeagueMembersOutcome> ExecuteListMembersAsync(string slug, CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueMissingUserClaim();
        }

        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, userId, ct);
        if (league is null)
        {
            return new LeagueNotFound();
        }

        if (league.CurrentUserRole is null)
        {
            return new LeagueForbidden("League host or admin membership is required.");
        }

        IReadOnlyList<LeagueMemberDto> members = await leagueStore.ListMembersAsync(league.LeagueId, ct);
        return new LeagueMembersOutcome(members);
    }

    private async Task<LeagueLookupOutcome> ExecuteLookupAsync(string slug, string? query, CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueMissingUserClaim();
        }

        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, userId, ct);
        if (league is null)
        {
            return new LeagueNotFound();
        }

        if (league.CurrentUserRole != LeagueMemberRole.Admin)
        {
            return new LeagueForbidden();
        }

        string trimmed = (query ?? string.Empty).Trim();
        if (trimmed.Length < 2)
        {
            return new LeagueValidationError("invalid_query", "Enter an exact username or email address.");
        }

        LeagueHostLookupDto? match = await leagueStore.LookupUserExactAsync(trimmed, ct);
        return match is null ? new LeagueNotFound() : match;
    }

    private async Task<LeagueInvitesOutcome> ExecuteListInvitesAsync(string slug, CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueMissingUserClaim();
        }

        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, userId, ct);
        if (league is null)
        {
            return new LeagueNotFound();
        }

        if (league.CurrentUserRole != LeagueMemberRole.Admin)
        {
            return new LeagueForbidden();
        }

        IReadOnlyList<LeagueHostInviteDto> invites = await inviteStore.ListInvitesAsync(league.LeagueId, ct);
        return new LeagueInvitesOutcome(invites);
    }

    private async Task<LeagueInviteCreateOutcome> ExecuteCreateInviteAsync(
        string slug,
        CreateLeagueHostInviteRequest request,
        CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueMissingUserClaim();
        }

        LeagueDetailDto? league = await leagueStore.GetBySlugAsync(slug, userId, ct);
        if (league is null)
        {
            return new LeagueNotFound();
        }

        if (league.CurrentUserRole != LeagueMemberRole.Admin)
        {
            return new LeagueForbidden();
        }

        string rawToken = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        string tokenHash = HashToken(rawToken);
        int days = Math.Clamp(request.ExpiresInDays <= 0 ? 7 : request.ExpiresInDays, 1, 30);
        string? email = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();

        LeagueHostInviteDto invite = await inviteStore.CreateInviteAsync(
            league.LeagueId,
            tokenHash,
            email,
            userId,
            DateTimeOffset.UtcNow.AddDays(days),
            ct);
        return new CreatedLeagueHostInviteDto(invite, rawToken);
    }

    private async Task<LeagueInviteAcceptOutcome> ExecuteAcceptInviteAsync(
        AcceptLeagueHostInviteRequest request,
        CancellationToken ct)
    {
        if (GetUserId() is not { } userId)
        {
            return new LeagueMissingUserClaim();
        }

        string token = (request.Token ?? string.Empty).Trim();
        if (token.Length < 16)
        {
            return new LeagueValidationError("invalid_token", "Invite token is missing or invalid.");
        }

        InviteAcceptResult result = await inviteStore.AcceptInviteAsync(HashToken(token), userId, ct);
        return result.Status switch
        {
            InviteAcceptStatus.Accepted => result,
            InviteAcceptStatus.NotFound => new LeagueInviteError(StatusCodes.Status404NotFound, "invite_not_found", "Invite link not found."),
            InviteAcceptStatus.Revoked => new LeagueInviteError(StatusCodes.Status410Gone, "invite_revoked", "This invite link has been revoked."),
            InviteAcceptStatus.AlreadyUsed => new LeagueInviteError(StatusCodes.Status409Conflict, "invite_used", "This invite link has already been used."),
            InviteAcceptStatus.Expired => new LeagueInviteError(StatusCodes.Status410Gone, "invite_expired", "This invite link has expired."),
            _ => new LeagueInviteError(StatusCodes.Status400BadRequest, "invite_invalid", "Invite link cannot be accepted.")
        };
    }

    private static string HashToken(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();

    private Guid? GetUserId()
    {
        string? raw = User.FindFirstValue(MusicallyClaimTypes.UserId);
        return Guid.TryParse(raw, out Guid id) ? id : null;
    }
}
