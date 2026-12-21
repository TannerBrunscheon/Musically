using System.Security.Cryptography;
using Musically.API.Contracts;
using Musically.API.Game.Engine;
using Musically.API.Game.Events;
using Musically.API.Game.Shared;

namespace Musically.API.Game.Teams;

/// <summary>
/// [Layer 2] Pure decision helpers for Match / Event Settings updates and ephemeral room team
/// creation, joining, leaving, switching, and unambiguous 4-character code generation.
/// </summary>
[EngineLayer(EngineTier.Feature, "Pure team lifecycle and match settings decisions")]
public static class TeamDecisions
{
    private const string CodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    public const int TeamCodeLength = 4;
    public const int MaxTeamNameLength = 32;

    public static MatchEventSettingsDto NormalizeMatchSettings(MatchEventSettingsDto? raw)
    {
        if (raw is null)
        {
            return MatchEventSettingsDto.Default;
        }

        CompetitionFormat format = Enum.IsDefined(raw.CompetitionFormat)
            ? raw.CompetitionFormat
            : CompetitionFormat.Solo;

        int maxTeamSize = Math.Clamp(
            raw.MaxTeamSize,
            MatchEventSettingsDto.MinMaxTeamSize,
            MatchEventSettingsDto.MaxMaxTeamSize);

        string? title = string.IsNullOrWhiteSpace(raw.EventTitle)
            ? null
            : raw.EventTitle.Trim();
        if (title is not null && title.Length > MatchEventSettingsDto.MaxEventTitleLength)
        {
            title = title[..MatchEventSettingsDto.MaxEventTitleLength].Trim();
        }

        return new MatchEventSettingsDto(
            format,
            maxTeamSize,
            raw.AllowTeamCreationInLobby,
            raw.RequireTeamCode,
            title,
            raw.RequireRegisteredAccount,
            raw.ShowTeamMembersOnStage);
    }

    public static MatchEventSettingsDto ApplyInitialMatchSettings(
        RoomRuntimeState state,
        MatchEventSettingsDto? rawSettings,
        DateTimeOffset nowUtc)
    {
        MatchEventSettingsDto normalized = NormalizeMatchSettings(rawSettings);
        state.RecordAndApplyEvent(new MatchSettingsUpdatedEvent(normalized), nowUtc);
        return normalized;
    }

    public static MatchEventSettingsDto DecideUpdateMatchSettings(
        RoomRuntimeState state,
        Guid hostUserId,
        string hostToken,
        MatchEventSettingsDto rawSettings,
        DateTimeOffset nowUtc)
    {
        HostAuthorization.VerifyHostCredentials(state, hostUserId, hostToken);
        MatchEventSettingsDto normalized = NormalizeMatchSettings(rawSettings);
        if (!state.IsLobby)
        {
            MatchEventSettingsDto withoutLiveFlags = normalized with
            {
                ShowTeamMembersOnStage = state.MatchSettings.ShowTeamMembersOnStage,
            };
            if (withoutLiveFlags != state.MatchSettings)
            {
                throw new InvalidOperationException("Match / Event Settings are locked once Round 1 has started.");
            }

            state.RecordAndApplyEvent(new MatchSettingsUpdatedEvent(normalized, false), nowUtc);
            return normalized;
        }

        bool clearTeams = state.MatchSettings.CompetitionFormat == CompetitionFormat.Teams &&
                          normalized.CompetitionFormat == CompetitionFormat.Solo &&
                          state.TeamsById.Count > 0;

        state.RecordAndApplyEvent(new MatchSettingsUpdatedEvent(normalized, clearTeams), nowUtc);
        return normalized;
    }

    public static RoomTeamDto DecideCreateTeam(
        RoomRuntimeState state,
        string playerSessionId,
        string rawTeamName,
        DateTimeOffset nowUtc)
    {
        EnsureTeamsModeEnabled(state);
        if (!state.IsLobby)
        {
            throw new InvalidOperationException("Teams can only be created while in the Lobby.");
        }

        if (!state.MatchSettings.AllowTeamCreationInLobby)
        {
            throw new InvalidOperationException("Team creation is disabled in this room's Match Settings.");
        }

        RoomPlayerState player = RequirePlayer(state, playerSessionId);
        string sanitizedName = SanitizeTeamName(rawTeamName);

        Guid teamId = Guid.NewGuid();
        string teamCode = GenerateUniqueTeamCode(state);
        state.RecordAndApplyEvent(new TeamCreatedEvent(teamId, sanitizedName, teamCode, player.PlayerSessionId), nowUtc);
        return BuildTeamDto(state, teamId);
    }

    public static RoomTeamDto DecideJoinTeam(
        RoomRuntimeState state,
        string playerSessionId,
        string rawTeamCode,
        DateTimeOffset nowUtc)
    {
        EnsureTeamsModeEnabled(state);
        if (!state.IsLobby && state.Options.Pacing.LockRoomAfterStart)
        {
            throw new InvalidOperationException("Team changes are locked after Round 1 starts.");
        }

        RoomPlayerState player = RequirePlayer(state, playerSessionId);
        if (!state.IsLobby && player.TeamId.HasValue)
        {
            throw new InvalidOperationException("Players cannot switch teams after Round 1 starts.");
        }

        string code = (rawTeamCode ?? string.Empty).Trim().ToUpperInvariant();
        if (code.Length == 0 || !state.TeamIdByCode.TryGetValue(code, out Guid teamId) || !state.TeamsById.ContainsKey(teamId))
        {
            throw new InvalidOperationException("Team code not found in this room.");
        }

        if (player.TeamId == teamId)
        {
            return BuildTeamDto(state, teamId);
        }

        int currentCount = state.PlayersBySessionId.Values.Count(p => p.TeamId == teamId);
        if (currentCount >= state.MatchSettings.MaxTeamSize)
        {
            throw new InvalidOperationException($"That team is full (max {state.MatchSettings.MaxTeamSize} players).");
        }

        state.RecordAndApplyEvent(new PlayerJoinedTeamEvent(player.PlayerSessionId, teamId, player.TeamId), nowUtc);
        return BuildTeamDto(state, teamId);
    }

    public static void DecideLeaveTeam(
        RoomRuntimeState state,
        string playerSessionId,
        DateTimeOffset nowUtc)
    {
        EnsureTeamsModeEnabled(state);
        if (!state.IsLobby)
        {
            throw new InvalidOperationException("Players cannot leave a team after Round 1 starts.");
        }

        RoomPlayerState player = RequirePlayer(state, playerSessionId);
        if (!player.TeamId.HasValue)
        {
            return;
        }

        Guid previousTeamId = player.TeamId.Value;
        bool willBeEmpty = state.PlayersBySessionId.Values.Count(p => p.TeamId == previousTeamId && p.PlayerSessionId != player.PlayerSessionId) == 0;
        state.RecordAndApplyEvent(new PlayerLeftTeamEvent(player.PlayerSessionId, previousTeamId, willBeEmpty), nowUtc);
    }

    public static RoomTeamDto DecideRenameTeam(
        RoomRuntimeState state,
        string playerSessionId,
        string rawTeamName,
        DateTimeOffset nowUtc)
    {
        EnsureTeamsModeEnabled(state);
        if (!state.IsLobby)
        {
            throw new InvalidOperationException("Teams can only be renamed while in the Lobby.");
        }

        RoomPlayerState player = RequirePlayer(state, playerSessionId);
        if (!player.TeamId.HasValue || !state.TeamsById.ContainsKey(player.TeamId.Value))
        {
            throw new InvalidOperationException("Join or create a team before renaming it.");
        }

        string sanitizedName = SanitizeTeamName(rawTeamName);
        state.RecordAndApplyEvent(new TeamRenamedEvent(player.TeamId.Value, sanitizedName), nowUtc);
        return BuildTeamDto(state, player.TeamId.Value);
    }

    public static string SanitizeTeamName(string? rawName)
    {
        string trimmed = (rawName ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            throw new InvalidOperationException("Please enter a team name.");
        }

        if (trimmed.Length > MaxTeamNameLength)
        {
            trimmed = trimmed[..MaxTeamNameLength].Trim();
        }

        return trimmed;
    }

    public static string GenerateUniqueTeamCode(RoomRuntimeState state)
    {
        Span<char> chars = stackalloc char[TeamCodeLength];
        for (int attempt = 0; attempt < 64; attempt++)
        {
            for (int i = 0; i < TeamCodeLength; i++)
            {
                chars[i] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];
            }

            string candidate = new(chars);
            if (!state.TeamIdByCode.ContainsKey(candidate))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Unable to allocate a unique team code for this room.");
    }

    public static RoomTeamDto BuildTeamDto(RoomRuntimeState state, Guid teamId)
    {
        RoomTeamState team = state.TeamsById[teamId];
        Guid[] members = state.PlayersBySessionId.Values
            .Where(p => p.TeamId == teamId)
            .OrderBy(p => p.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.PublicPlayerId)
            .Select(p => p.PublicPlayerId)
            .ToArray();
        return team.ToDto(members);
    }

    public static IReadOnlyList<RoomTeamDto> BuildAllTeamDtos(RoomRuntimeState state)
    {
        if (state.MatchSettings.CompetitionFormat != CompetitionFormat.Teams || state.TeamsById.Count == 0)
        {
            return [];
        }

        return state.TeamsById.Values
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(t => t.CreatedAtUtc)
            .Select(t => BuildTeamDto(state, t.TeamId))
            .ToArray();
    }

    private static void EnsureTeamsModeEnabled(RoomRuntimeState state)
    {
        if (state.MatchSettings.CompetitionFormat != CompetitionFormat.Teams)
        {
            throw new InvalidOperationException("Teams Mode is not enabled for this room.");
        }
    }

    private static RoomPlayerState RequirePlayer(RoomRuntimeState state, string playerSessionId)
    {
        string normalized = (playerSessionId ?? string.Empty).Trim().ToLowerInvariant();
        if (!state.PlayersBySessionId.TryGetValue(normalized, out RoomPlayerState? player))
        {
            throw new InvalidOperationException("Join the room as a player before managing a team.");
        }

        return player;
    }
}
