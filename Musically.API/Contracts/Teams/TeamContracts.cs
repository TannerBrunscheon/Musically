namespace Musically.API.Contracts;

/// <summary>
/// Competition format for a room or league match. Separate from <see cref="RoomOptionsDto"/>
/// Game Rules so League Settings (#67) can pre-fill Match / Event Settings directly.
/// </summary>
public enum CompetitionFormat
{
    Solo = 0,
    Teams = 1
}

/// <summary>
/// Single-game Match / Event Settings exposed on the Setup tab and bottom of the in-room Settings tab.
/// Lobby-locked once Round 1 begins.
/// </summary>
[GenerateSerializer]
public sealed record MatchEventSettingsDto(
    [property: Id(0)] CompetitionFormat CompetitionFormat = CompetitionFormat.Solo,
    [property: Id(1)] int MaxTeamSize = 6,
    [property: Id(2)] bool AllowTeamCreationInLobby = true,
    [property: Id(3)] bool RequireTeamCode = false,
    [property: Id(4)] string? EventTitle = null,
    [property: Id(5)] bool RequireRegisteredAccount = false,
    [property: Id(6)] bool ShowTeamMembersOnStage = true,
    [property: Id(7)] Guid? LeagueId = null,
    [property: Id(8)] bool CountsTowardStandings = true)
{
    public const int MinMaxTeamSize = 2;
    public const int MaxMaxTeamSize = 12;
    public const int DefaultMaxTeamSize = 6;
    public const int MaxEventTitleLength = 80;
    public static MatchEventSettingsDto Default { get; } = new();
}

/// <summary>
/// Public team metadata included on sync snapshots and Lobby updates.
/// </summary>
[GenerateSerializer]
public sealed record RoomTeamDto(
    [property: Id(0)] Guid TeamId,
    [property: Id(1)] string Name,
    [property: Id(2)] string TeamCode,
    [property: Id(3)] int MemberCount,
    [property: Id(4)] IReadOnlyList<Guid> MemberPlayerIds);
